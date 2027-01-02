using SteamKit2;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Codec.Services.Steam;

/// <summary>The right to a package of games and add-ons. The owner is someone else in the Steam family when it is borrowed.</summary>
internal sealed record SteamLicense(uint PackageId, uint OwnerId, ELicenseType Type, ELicenseFlags Flags)
{
    private const ELicenseFlags Invalid =
        ELicenseFlags.Expired |
        ELicenseFlags.CancelledByUser |
        ELicenseFlags.CancelledByAdmin |
        ELicenseFlags.CancelledByFriendlyFraudLock |
        ELicenseFlags.CancelledByPartner |
        ELicenseFlags.NotActivated |
        ELicenseFlags.PendingRefund;

    private bool IsValid => PackageId != 0 && Type != ELicenseType.NoLicense && (Flags & Invalid) == 0;
    private bool IsBorrowed => (Flags & ELicenseFlags.Borrowed) != 0;

    public bool IsOwnedBy(uint account) => IsValid && !IsBorrowed && OwnerId == account;
    public bool IsLentTo(uint account) => IsValid && IsBorrowed && OwnerId != account;
}

/// <summary>
/// Reads <c>licensecache</c>, in which Steam keeps the licences of an account: a message of the kind
/// <c>CMsgClientLicenseList</c> and its CRC-32, hidden behind a stream of numbers that begins with the account id.
/// </summary>
internal static class SteamLicenses
{
    /// <summary>Throws an <see cref="InvalidDataException"/> for a damaged file, one of another account and a new format.</summary>
    public static IReadOnlyList<SteamLicense> Read(ReadOnlySpan<byte> file, uint account)
    {
        if (file.Length < sizeof(uint))
            throw new InvalidDataException("The licences are cut off.");
        byte[] plain = file.ToArray();
        Mask(plain, account);

        ReadOnlySpan<byte> message = plain.AsSpan(0, plain.Length - sizeof(uint));
        if (SteamChecksum.Of(message) != BinaryPrimitives.ReadUInt32LittleEndian(plain.AsSpan(message.Length)))
            throw new InvalidDataException("The licences do not match their checksum.");

        var licenses = new List<SteamLicense>();
        var list = new MessageReader(message);
        while (list.Next(out int field))
        {
            if (field == 2)
                licenses.Add(ReadLicense(list.Content));
        }
        return licenses;
    }

    /// <summary>Hides the content of the file, or brings it back.</summary>
    internal static void Mask(Span<byte> content, uint account)
    {
        var mask = new SteamMask(account);
        foreach (ref byte part in content)
            part ^= mask.Next();
    }

    private static SteamLicense ReadLicense(ReadOnlySpan<byte> message)
    {
        uint package = 0, owner = 0;
        ELicenseType type = ELicenseType.NoLicense;
        ELicenseFlags flags = ELicenseFlags.None;
        var fields = new MessageReader(message);
        while (fields.Next(out int field))
        {
            switch (field)
            {
                case 1: package = (uint)fields.Number; break;
                case 7: flags = (ELicenseFlags)fields.Number; break;
                case 9: type = (ELicenseType)fields.Number; break;
                case 12: owner = (uint)fields.Number; break;
            }
        }
        return new SteamLicense(package, owner, type, flags);
    }

    /// <summary>The fields of a protobuf message, one after the other.</summary>
    private ref struct MessageReader(ReadOnlySpan<byte> message)
    {
        private SteamBinaryReader _reader = new(message);

        public ulong Number { get; private set; }
        public ReadOnlySpan<byte> Content { get; private set; }

        public bool Next(out int field)
        {
            field = 0;
            if (_reader.IsAtEnd)
                return false;
            ulong key = Variable();
            field = (int)(key >> 3);
            Number = 0;
            Content = default;
            switch (key & 7)
            {
                case 0: Number = Variable(); break;
                case 1: _reader.Bytes(8); break;
                case 2: Content = _reader.Bytes(checked((int)Variable())); break;
                case 5: _reader.Bytes(4); break;
                default: throw new InvalidDataException("The licences have a field of an unknown kind.");
            }
            return true;
        }

        private ulong Variable()
        {
            ulong value = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                byte part = _reader.Byte();
                value |= (ulong)(part & 127) << shift;
                if (part < 128)
                    return value;
            }
            throw new InvalidDataException("A number in the licences has no end.");
        }
    }

    /// <summary>
    /// The numbers that hide the file: the generator <c>ran1</c> from Numerical Recipes, as Valve's Source SDK uses it for
    /// whole numbers from 32 to 126.
    /// </summary>
    private struct SteamMask
    {
        private const int Range = 95;
        private const int Modulus = int.MaxValue;
        private const int Places = 32;
        private const int Warmup = 8;
        private const long Highest = int.MaxValue - 0x80000000L % Range;

        private readonly int[] _shuffled = new int[Places];
        private int _state;
        private int _last;

        public SteamMask(uint seed)
        {
            _state = Math.Max(1, Math.Abs(unchecked((int)seed)));
            for (int i = Places + Warmup - 1; i >= 0; i--)
            {
                int next = Step();
                if (i < Places)
                    _shuffled[i] = next;
            }
            _last = _shuffled[0];
        }

        private int Step() => _state = (int)(16807L * _state % Modulus);

        public byte Next()
        {
            do
            {
                int next = Step();
                int place = _last / (1 + (Modulus - 1) / Places);
                _last = _shuffled[place];
                _shuffled[place] = next;
            }
            while (_last > Highest);
            return (byte)(32 + _last % Range);
        }
    }
}

/// <summary>The CRC-32 that Steam puts behind what it writes.</summary>
internal static class SteamChecksum
{
    private static readonly uint[] Table = CreateTable();

    public static uint Of(ReadOnlySpan<byte> content)
    {
        uint sum = uint.MaxValue;
        foreach (byte part in content)
            sum = Table[(byte)(sum ^ part)] ^ (sum >> 8);
        return ~sum;
    }

    private static uint[] CreateTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
                value = (value >> 1) ^ ((value & 1) * 0xEDB88320);
            table[i] = value;
        }
        return table;
    }
}
