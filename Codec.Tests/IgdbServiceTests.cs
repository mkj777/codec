using Codec.Models;
using Codec.Services.Fetching;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Codec.Tests
{
    [Trait("Story", "US-053")]
    public sealed class IgdbServiceTests
    {
        [Fact]
        public async Task FindSteamIdByIgdbIdAsync_UsesExternalGamesUid()
        {
            string? capturedUri = null;
            string? capturedBody = null;
            var service = CreateService((uri, body) =>
            {
                capturedUri = uri;
                capturedBody = body;
                return JsonResponse("""
                [{
                  "id": 2035022,
                  "game": 2074,
                  "name": "Need for Speed Rivals",
                  "uid": "1262600"
                }]
                """);
            });

            int? steamId = await service.FindSteamIdByIgdbIdAsync(2074);

            Assert.Equal(1262600, steamId);
            Assert.Contains("/external_games", capturedUri);
            Assert.Contains("fields game, name, uid;", capturedBody);
            Assert.Contains("where game = 2074 & external_game_source = 1;", capturedBody);
        }

        [Fact]
        public async Task FindSteamIdByIgdbIdAsync_ReturnsNullWhenNoSteamExternalGameExists()
        {
            var service = CreateService((_, _) => JsonResponse("[]"));

            int? steamId = await service.FindSteamIdByIgdbIdAsync(2074);

            Assert.Null(steamId);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_SkipsReleaseYearMismatches()
        {
            string? capturedBody = null;
            var service = CreateService((_, body) =>
            {
                capturedBody = body;
                return JsonResponse($$"""
                [
                  {
                    "id": 24780,
                    "name": "SimCity 4 Deluxe Edition",
                    "first_release_date": {{UnixDate(2010, 7, 20)}}
                  },
                  {
                    "id": 1234,
                    "name": "SimCity",
                    "first_release_date": {{UnixDate(2013, 3, 5)}}
                  }
                ]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("SimCity", new HashSet<int> { 2013 });

            Assert.Equal(1234, match.Id);
            Assert.Equal(2013, match.ReleaseYear);
            Assert.Contains("where name ~ \"SimCity\"", capturedBody);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_AsksForTheExactTitleBeforeSearching()
        {
            int gamesCalls = 0;
            string? exactBody = null;
            var service = CreateService((uri, body) =>
            {
                gamesCalls++;
                if (body.StartsWith("search ", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse($$"""
                    [{
                      "id": 24780,
                      "name": "SimCity 4 Deluxe Edition",
                      "first_release_date": {{UnixDate(2010, 7, 20)}}
                    }]
                    """);
                }

                exactBody = body;
                return JsonResponse($$"""
                [{
                  "id": 1274,
                  "name": "SimCity",
                  "first_release_date": {{UnixDate(2013, 3, 5)}},
                  "release_dates": [{ "date": {{UnixDate(2013, 3, 5)}} }]
                }]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("SimCity", new HashSet<int> { 2013 });

            Assert.Equal(1274, match.Id);
            Assert.Equal(2013, match.ReleaseYear);
            Assert.Equal(1, gamesCalls);
            Assert.Contains("where name ~ \"SimCity\" | slug = (\"simcity\", \"simcity--1\",", exactBody);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_PrefersNewestExactName()
        {
            var service = CreateService((_, _) => JsonResponse($$"""
            [
              { "id": 10, "name": "Resident Evil 2", "first_release_date": {{UnixDate(1998, 1, 21)}} },
              { "id": 20, "name": "Resident Evil 2", "first_release_date": {{UnixDate(2019, 1, 25)}} },
              { "id": 30, "name": "Resident Evil 2: Extra DLC", "first_release_date": {{UnixDate(2020, 1, 1)}} }
            ]
            """));

            var match = await service.FindIgdbMatchByNameAsync("Resident Evil 2", allowedReleaseYears: null);

            Assert.Equal(20, match.Id);
            Assert.Equal(2019, match.ReleaseYear);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_PrefersMainGameHasteOverOlderMod()
        {
            var service = CreateService((uri, body) =>
            {
                return JsonResponse($$"""
                [
                  {
                    "id": 221845,
                    "name": "Haste",
                    "first_release_date": {{UnixDate(2021, 9, 22)}},
                    "game_type": { "type": "Mod" }
                  },
                  {
                    "id": 228918,
                    "name": "Haste",
                    "first_release_date": {{UnixDate(2025, 4, 1)}},
                    "game_type": { "type": "Main Game" },
                    "external_games": [{ "name": "HASTE: Broken Worlds", "uid": "1796470", "external_game_source": 1 }]
                  }
                ]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("Haste", allowedReleaseYears: null);

            Assert.Equal(228918, match.Id);
            Assert.Equal(2025, match.ReleaseYear);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_NormalizesTrademark_AndBringsTheSteamIdAlong()
        {
            var bodies = new List<string>();
            var service = CreateService((_, body) =>
            {
                bodies.Add(body);
                return JsonResponse($$"""
                [{
                  "id": 2074,
                  "name": "Need for Speed Rivals",
                  "first_release_date": {{UnixDate(2013, 11, 15)}},
                  "external_games": [
                    { "uid": "need-for-speed-rivals", "external_game_source": 5 },
                    { "name": "Need for Speed Rivals", "uid": "1262600", "external_game_source": 1 }
                  ]
                }]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("Need for SpeedTM Rivals", allowedReleaseYears: null);
            int? steamId = await service.FindSteamIdByIgdbIdAsync(2074);

            Assert.Equal(2074, match.Id);
            Assert.Equal(2013, match.ReleaseYear);
            Assert.Equal(1262600, steamId);
            string body = Assert.Single(bodies);
            Assert.Contains("where name ~ \"Need for Speed Rivals\"", body);
            Assert.DoesNotContain("SpeedTM", body);
        }

        [Fact]
        public async Task FindSteamIdByIgdbIdAsync_DoesNotAskAgain_WhenTheNameLookupSawNoSteamApp()
        {
            int calls = 0;
            var service = CreateService((_, _) =>
            {
                calls++;
                return JsonResponse("""[{ "id": 125174, "name": "Overwatch" }]""");
            });

            await service.FindIgdbMatchByNameAsync("Overwatch");

            Assert.Null(await service.FindSteamIdByIgdbIdAsync(125174));
            Assert.Equal(1, calls);
        }

        [Fact]
        public async Task FindSteamIdByIgdbIdAsync_LetsSteamChoose_WhenIgdbListsSeveralAppsForAGame()
        {
            IReadOnlyList<int>? offered = null;
            var service = new IgdbService(
                new HttpClient(new DelegateHandler((_, _) => JsonResponse("""
                [
                  { "game": 9630, "name": "Fallout Franchise Advertising App", "uid": "379850" },
                  { "game": 9630, "name": "Fallout 4", "uid": "377160" }
                ]
                """))),
                pickSteamApp: apps =>
                {
                    offered = apps;
                    return Task.FromResult<int?>(377160);
                });

            Assert.Equal(377160, await service.FindSteamIdByIgdbIdAsync(9630));
            Assert.Equal([379850, 377160], offered!);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_FindsATitleWithAColon_WithoutASearch()
        {
            var bodies = new List<string>();
            var service = CreateService((_, body) =>
            {
                bodies.Add(body);
                return JsonResponse($$"""
                [{
                  "id": 2074,
                  "name": "Need for Speed: Rivals",
                  "slug": "need-for-speed-rivals",
                  "first_release_date": {{UnixDate(2013, 11, 15)}}
                }]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("Need for Speed Rivals");

            Assert.Equal(2074, match.Id);
            Assert.Contains("slug = (\"need-for-speed-rivals\", \"need-for-speed-rivals--1\",", Assert.Single(bodies));
        }

        [Fact]
        public async Task GamesLookedUpTogether_ShareOneRequest_AndEachGetsItsOwn()
        {
            var bodies = new List<string>();
            var service = CreateService((_, body) =>
            {
                bodies.Add(body);
                return JsonResponse("""
                [
                  { "id": 1, "name": "PORTAL", "slug": "portal" },
                  { "id": 2, "name": "Hades", "slug": "hades" },
                  { "id": 3, "name": "Star Wars: Battlefront II", "slug": "star-wars-battlefront-ii--1" }
                ]
                """);
            });

            var matches = await Task.WhenAll(
                service.FindIgdbMatchByNameAsync("Portal"),
                service.FindIgdbMatchByNameAsync("Hades"),
                service.FindIgdbMatchByNameAsync("Star Wars Battlefront II"));

            Assert.Equal([1, 2, 3], matches.Select(match => match.Id));
            string body = Assert.Single(bodies);
            Assert.Contains("where name ~ \"Portal\" | name ~ \"Hades\" | name ~ \"Star Wars Battlefront II\" | name ~ \"Star Wars Battlefront 2\" | slug = (", body);
        }

        [Fact]
        public async Task SteamGamesLookedUpTogether_ShareOneRequest_AndEachGetsItsOwn()
        {
            var bodies = new List<string>();
            var service = CreateService((_, body) =>
            {
                bodies.Add(body);
                return JsonResponse("""[{ "game": 72, "uid": "620" }, { "game": 71, "uid": "400" }]""");
            });

            int?[] games = await Task.WhenAll(
                service.FindIgdbIdBySteamIdAsync(400),
                service.FindIgdbIdBySteamIdAsync(620),
                service.FindIgdbIdBySteamIdAsync(10));

            Assert.Equal([71, 72, null], games);
            Assert.Contains("where uid = (\"400\", \"620\", \"10\") & external_game_source = 1;", Assert.Single(bodies));
        }

        [Fact]
        public async Task MoreGamesThanFitOneQuestion_StillShareARequest()
        {
            int requests = 0;
            var bodies = new List<string>();
            var service = CreateService(
                (_, body) =>
                {
                    bodies.Add(body);
                    return JsonResponse("[" + string.Join(",", Enumerable.Range(1, 30).Select(id => $$"""{ "id": {{id}}, "name": "Game {{id}}x" }""")) + "]");
                },
                onRequest: () => requests++);

            var matches = await Task.WhenAll(Enumerable.Range(1, 30).Select(id => service.FindIgdbMatchByNameAsync($"Game {id}x")));

            Assert.Equal(Enumerable.Range(1, 30), matches.Select(match => match.Id ?? 0));
            Assert.Equal(1, requests);
            Assert.Equal(2, bodies.Count);
        }

        [Fact]
        public async Task AllowedYears_AreOnlyWaitedForOnceIgdbWasAsked()
        {
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = CreateService((_, _) =>
            {
                asked.TrySetResult();
                return JsonResponse($$"""
                [
                  { "id": 1, "name": "Prey", "slug": "prey", "first_release_date": {{UnixDate(2006, 7, 11)}} },
                  { "id": 2, "name": "Prey", "slug": "prey--1", "first_release_date": {{UnixDate(2017, 5, 5)}} }
                ]
                """);
            });
            var years = new TaskCompletionSource<IReadOnlySet<int>?>();

            var match = service.FindIgdbMatchByNameAsync("Prey", years.Task);
            await asked.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            years.SetResult(new HashSet<int> { 2006 });

            Assert.Equal(1, (await match).Id);
        }

        [Theory]
        [InlineData("Slay the Spire 2", "Slay the Spire II")]
        [InlineData("Final Fantasy XV", "Final Fantasy 15")]
        [InlineData("Quake II RTX", "Quake 2 RTX")]
        [InlineData("Portal", null)]
        [InlineData("Mega Man X", null)]
        [InlineData("1942", null)]
        [InlineData("Cyberpunk 2077", null)]
        [InlineData("Among Us 1", null)]
        public void WithOtherNumeral_WritesTheNumberTheOtherWay(string title, string? expected) =>
            Assert.Equal(expected, IgdbService.WithOtherNumeral(title));

        [Fact]
        public async Task FindIgdbMatchByNameAsync_FindsATitleWhoseNumberIsWrittenDifferently_WithoutASearch()
        {
            var bodies = new List<string>();
            var service = CreateService((_, body) =>
            {
                bodies.Add(body);
                return JsonResponse("""[{ "id": 296831, "name": "Slay the Spire II", "slug": "slay-the-spire-ii" }]""");
            });

            var match = await service.FindIgdbMatchByNameAsync("Slay the Spire 2");

            Assert.Equal(296831, match.Id);
            Assert.Contains("name ~ \"Slay the Spire 2\" | name ~ \"Slay the Spire II\"", Assert.Single(bodies));
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_PrefersTheTitleAsItIsWritten()
        {
            var service = CreateService((_, _) => JsonResponse("""
            [
              { "id": 1, "name": "Mafia II", "slug": "mafia-ii" },
              { "id": 2, "name": "Mafia 2", "slug": "mafia-2" }
            ]
            """));

            Assert.Equal(2, (await service.FindIgdbMatchByNameAsync("Mafia 2")).Id);
            Assert.Equal(1, (await service.FindIgdbMatchByNameAsync("Mafia II")).Id);
        }

        [Fact]
        public async Task WarmUpAsync_StaysQuiet_WhenIgdbCannotBeReached()
        {
            var service = CreateService((_, _) => throw new HttpRequestException("network down"));

            await service.WarmUpAsync();
        }

        [Fact]
        public async Task ANameIgdbRejects_DoesNotCostTheOthersTheirAnswer()
        {
            var service = CreateService((_, body) => body.Contains("Broken", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("[]") }
                : JsonResponse("""
                [
                  { "id": 1, "name": "Portal", "slug": "portal" },
                  { "id": 2, "name": "Hades", "slug": "hades" }
                ]
                """));

            var portal = service.FindIgdbMatchByNameAsync("Portal");
            var broken = service.FindIgdbMatchByNameAsync("Broken");
            var hades = service.FindIgdbMatchByNameAsync("Hades");

            Assert.Equal(1, (await portal).Id);
            Assert.Equal(2, (await hades).Id);
            await Assert.ThrowsAsync<HttpRequestException>(() => broken);
        }

        [Fact]
        public async Task WhichGameItIs_IsAskedBeforeWhatThereIsToSayAboutIt()
        {
            var order = new List<string>();
            var service = CreateService((uri, body) =>
            {
                lock (order)
                    order.Add(body.Contains("name ~", StringComparison.Ordinal) ? "name" : "details");
                return JsonResponse("""[{ "id": 1, "name": "Portal", "game_id": 1 }]""");
            });

            await Task.WhenAll(
                service.PopulateFromIgdbAsync(new Game { IgdbId = 1, SteamID = 400 }),
                service.FindIgdbMatchByNameAsync("Portal"));

            Assert.Equal("name", order[0]);
            Assert.Contains("details", order);
        }

        [Fact]
        public async Task NoMoreThanFourRequests_StartWithinASecond()
        {
            var starts = new List<long>();
            var service = CreateService((_, body) =>
            {
                if (!body.StartsWith("search ", StringComparison.Ordinal))
                    return JsonResponse("[]");
                lock (starts)
                    starts.Add(System.Diagnostics.Stopwatch.GetTimestamp());
                return JsonResponse("[]");
            });

            await Task.WhenAll(Enumerable.Range(1, 7).Select(number => service.FindIgdbMatchByNameAsync($"Unknown {number}")));

            Assert.Equal(7, starts.Count);
            Assert.All(Enumerable.Range(4, 3), index =>
                Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(starts[index - 4], starts[index]).TotalMilliseconds >= 950));
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_StripsTrailingDomainTagBeforeSearch()
        {
            string? capturedGamesBody = null;
            string? capturedTitleBody = null;
            var service = CreateService((uri, body) =>
            {
                if (body.Contains("where name ~", StringComparison.Ordinal))
                {
                    capturedTitleBody = body;
                    return JsonResponse("[]");
                }

                capturedGamesBody = body;
                return JsonResponse($$"""
                [{
                  "id": 3299120,
                  "name": "CloverPit",
                  "first_release_date": {{UnixDate(2025, 9, 26)}}
                }]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("CloverPit-SteamGG.NET", allowedReleaseYears: null);

            Assert.Equal(3299120, match.Id);
            Assert.NotNull(capturedGamesBody);
            Assert.Contains("where name ~ \"CloverPit\"", capturedTitleBody);
            Assert.Contains("search \"Clover Pit\";", capturedGamesBody!);
            Assert.DoesNotContain("SteamGG", capturedGamesBody!);
            Assert.DoesNotContain(".NET", capturedGamesBody!, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_PrefersRemakeOverRemasterWithDisambiguatedSteamName()
        {
            var service = CreateService((uri, body) =>
            {
                return JsonResponse($$"""
                [
                  {
                    "id": 19686,
                    "name": "Resident Evil 2",
                    "first_release_date": {{UnixDate(2019, 1, 25)}},
                    "game_type": { "type": "remake" },
                    "external_games": [{ "name": "RESIDENT EVIL 2 / BIOHAZARD RE:2", "uid": "883710", "external_game_source": 1 }]
                  },
                  {
                    "id": 396728,
                    "name": "Resident Evil 2",
                    "first_release_date": {{UnixDate(2024, 8, 27)}},
                    "game_type": { "type": "remaster" },
                    "external_games": [{ "name": "Resident Evil 2 (1998)", "uid": "4249110", "external_game_source": 1 }]
                  }
                ]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("Resident Evil 2", allowedReleaseYears: null);

            Assert.Equal(19686, match.Id);
            Assert.Equal(2019, match.ReleaseYear);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_FallsBackToTheTitleWithoutItsSuffix_WhenThePrimaryMatchIsWeak()
        {
            var bodies = new List<string>();
            var service = CreateService((uri, body) =>
            {
                bodies.Add(body);
                if (body.StartsWith("search ", StringComparison.Ordinal))
                {
                    return JsonResponse($$"""
                    [{
                      "id": 41858,
                      "name": "Resident Evil 6 Remastered",
                      "first_release_date": {{UnixDate(2016, 3, 29)}},
                      "game_type": { "type": "remaster" }
                    }]
                    """);
                }

                return JsonResponse($$"""
                [
                  {
                    "id": 424,
                    "name": "Resident Evil",
                    "first_release_date": {{UnixDate(1996, 3, 22)}},
                    "game_type": { "type": "main_game" }
                  },
                  {
                    "id": 8254,
                    "name": "Resident Evil",
                    "first_release_date": {{UnixDate(2014, 11, 27)}},
                    "game_type": { "type": "remaster" }
                  }
                ]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("Resident Evil HD Remaster", allowedReleaseYears: null);

            Assert.Equal(8254, match.Id);
            Assert.Equal(2014, match.ReleaseYear);
            Assert.Equal(2, bodies.Count);
            Assert.Contains("name ~ \"Resident Evil HD Remaster\" | name ~ \"Resident Evil\"", bodies[0]);
            Assert.StartsWith("search \"Resident Evil HD Remaster\";", bodies[1]);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_AcceptsCopyrightYearMatchAgainstPlatformReleaseDate()
        {
            var service = CreateService((uri, _) =>
            {
                return JsonResponse($$"""
                [{
                  "id": 1942,
                  "name": "God of War",
                  "first_release_date": {{UnixDate(2018, 4, 20)}},
                  "release_dates": [
                    { "date": {{UnixDate(2018, 4, 20)}} },
                    { "date": {{UnixDate(2022, 1, 14)}} }
                  ],
                  "game_type": { "type": "main_game" }
                }]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("God of War", new HashSet<int> { 2021 });

            Assert.Equal(1942, match.Id);
            Assert.Equal(2018, match.ReleaseYear);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_AllowsOneYearCopyrightTolerance()
        {
            var service = CreateService((uri, _) =>
            {
                return JsonResponse($$"""
                [{
                  "id": 1234,
                  "name": "SimCity",
                  "first_release_date": {{UnixDate(2012, 12, 31)}}
                }]
                """);
            });

            var match = await service.FindIgdbMatchByNameAsync("SimCity", new HashSet<int> { 2013 });

            Assert.Equal(1234, match.Id);
            Assert.Equal(2012, match.ReleaseYear);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_ReturnsNullWhenCopyrightYearCannotMatch()
        {
            var service = CreateService((_, _) => JsonResponse($$"""
            [{
              "id": 24780,
              "name": "SimCity 4 Deluxe Edition",
              "first_release_date": {{UnixDate(2010, 7, 20)}}
            }]
            """));

            var match = await service.FindIgdbMatchByNameAsync("SimCity", new HashSet<int> { 2013 });

            Assert.Null(match.Id);
            Assert.Null(match.ReleaseYear);
        }

        [Fact]
        public async Task FindIgdbMatchByNameAsync_ReturnsNullWhenCopyrightYearExistsButReleaseDateMissing()
        {
            var service = CreateService((_, _) => JsonResponse("""
            [{
              "id": 999,
              "name": "SimCity"
            }]
            """));

            var match = await service.FindIgdbMatchByNameAsync("SimCity", new HashSet<int> { 2013 });

            Assert.Null(match.Id);
            Assert.Null(match.ReleaseYear);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_ForVersionRecord_StoresOriginalReleaseMetadata()
        {
            var service = CreateService((uri, body) =>
            {
                if (uri.Contains("/game_time_to_beats", StringComparison.OrdinalIgnoreCase))
                    return JsonResponse("[]");

                return JsonResponse($$"""
                [{
                  "id": 100,
                  "name": "Doom Remastered",
                  "first_release_date": {{UnixDate(2025, 8, 1)}},
                  "game_type": { "type": "remaster" },
                  "version_parent": {
                    "id": 10,
                    "name": "Doom",
                    "first_release_date": {{UnixDate(1994, 1, 1)}}
                  }
                }]
                """);
            });

            var game = new Game { IgdbId = 100 };
            await service.PopulateFromIgdbAsync(game);

            Assert.Equal(new DateTime(2025, 8, 1), game.ReleaseDate?.Date);
            Assert.Equal(new DateTime(1994, 1, 1), game.OriginalReleaseDate?.Date);
            Assert.Equal("Doom", game.OriginalGameName);
            Assert.Equal(10, game.IgdbVersionParentId);
            Assert.Equal(9, game.IgdbCategory);
            Assert.Equal("Remaster", game.IgdbCategoryName);
            Assert.True(game.IsRemakeOrRemaster);
            Assert.True(game.HasOriginalReleaseDate);
            Assert.Equal("Originally released: 1994", game.OriginalReleaseDisplay);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_ForMainGame_ClearsOriginalReleaseMetadata()
        {
            var service = CreateService((uri, body) =>
            {
                if (uri.Contains("/game_time_to_beats", StringComparison.OrdinalIgnoreCase))
                    return JsonResponse("[]");

                return JsonResponse($$"""
                [{
                  "id": 20,
                  "name": "Doom",
                  "first_release_date": {{UnixDate(1994, 1, 1)}},
                  "game_type": { "type": "main_game" }
                }]
                """);
            });

            var game = new Game
            {
                IgdbId = 20,
                OriginalGameName = "Old Parent",
                OriginalReleaseDate = new DateTime(1980, 1, 1),
                IgdbVersionParentId = 1,
                IgdbCategory = 9
            };

            await service.PopulateFromIgdbAsync(game);

            Assert.Null(game.OriginalReleaseDate);
            Assert.Null(game.OriginalGameName);
            Assert.Null(game.IgdbVersionParentId);
            Assert.Equal(0, game.IgdbCategory);
            Assert.Equal("Main Game", game.IgdbCategoryName);
            Assert.False(game.IsRemakeOrRemaster);
            Assert.False(game.HasOriginalReleaseDate);
            Assert.Equal(string.Empty, game.OriginalReleaseDisplay);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_ForPortWithoutParent_ClearsOriginalReleaseMetadata()
        {
            var service = CreateService((uri, body) =>
            {
                if (uri.Contains("/game_time_to_beats", StringComparison.OrdinalIgnoreCase))
                    return JsonResponse("[]");

                return JsonResponse($$"""
                [{
                  "id": 30,
                  "name": "Mystery Port",
                  "first_release_date": {{UnixDate(2020, 1, 1)}},
                  "game_type": { "type": "port" }
                }]
                """);
            });

            var game = new Game
            {
                IgdbId = 30,
                OriginalGameName = "Old Parent",
                OriginalReleaseDate = new DateTime(1980, 1, 1),
                IgdbVersionParentId = 1,
                IgdbCategory = 9
            };

            await service.PopulateFromIgdbAsync(game);

            Assert.Null(game.OriginalReleaseDate);
            Assert.Null(game.OriginalGameName);
            Assert.Null(game.IgdbVersionParentId);
            Assert.Equal(11, game.IgdbCategory);
            Assert.Equal("Port", game.IgdbCategoryName);
            Assert.False(game.IsRemakeOrRemaster);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_WhenVersionParentAbsent_FallsBackToNameSearch()
        {
            // game_type=remaster but no version_parent, which triggers the name-strip fallback
            var service = CreateService((uri, body) =>
            {
                if (uri.Contains("/game_time_to_beats", StringComparison.OrdinalIgnoreCase))
                    return JsonResponse("[]");

                // Main game fetch (id = 40, "Doom Remastered", no version_parent)
                if (body.Contains("where id = 40;", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse($$"""
                    [{
                      "id": 40,
                      "name": "Doom Remastered",
                      "first_release_date": {{UnixDate(2025, 8, 1)}},
                      "game_type": { "type": "remaster" }
                    }]
                    """);
                }

                // Name fallback: search for "Doom"
                if (body.Contains("name = \"Doom\"", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse($$"""
                    [{
                      "id": 10,
                      "name": "Doom",
                      "first_release_date": {{UnixDate(1994, 1, 1)}}
                    }]
                    """);
                }

                return JsonResponse("[]");
            });

            var game = new Game { IgdbId = 40 };
            await service.PopulateFromIgdbAsync(game);

            Assert.Equal("Doom", game.OriginalGameName);
            Assert.Equal(new DateTime(1994, 1, 1), game.OriginalReleaseDate?.Date);
            Assert.Equal(9, game.IgdbCategory);
            Assert.True(game.IsRemakeOrRemaster);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_UsesParentGameFieldWhenVersionParentAbsent()
        {
            var service = CreateService((uri, body) =>
            {
                if (uri.Contains("/game_time_to_beats", StringComparison.OrdinalIgnoreCase))
                    return JsonResponse("[]");

                // Main game fetch (id = 50, remaster, parent_game = 10, no version_parent)
                if (body.Contains("where id = 50;", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse($$"""
                    [{
                      "id": 50,
                      "name": "BioShock Remastered",
                      "first_release_date": {{UnixDate(2016, 9, 13)}},
                      "game_type": { "type": "remaster" },
                      "parent_game": 10
                    }]
                    """);
                }

                // Fetch parent by id=10
                if (body.Contains("where id = 10;", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse($$"""
                    [{
                      "id": 10,
                      "name": "BioShock",
                      "first_release_date": {{UnixDate(2007, 8, 21)}}
                    }]
                    """);
                }

                return JsonResponse("[]");
            });

            var game = new Game { IgdbId = 50 };
            await service.PopulateFromIgdbAsync(game);

            Assert.Equal("BioShock", game.OriginalGameName);
            Assert.Equal(new DateTime(2007, 8, 21), game.OriginalReleaseDate?.Date);
            Assert.Equal(10, game.IgdbVersionParentId);
            Assert.True(game.IsRemakeOrRemaster);
        }

        [Fact]
        public void HydrationSnapshot_CopiesOriginalReleaseMetadata()
        {
            var source = new Game
            {
                IgdbId = 2074,
                OriginalReleaseDate = new DateTime(1994, 1, 1),
                OriginalGameName = "Doom",
                IgdbVersionParentId = 10,
                IgdbCategory = 9,
                IgdbCategoryName = "Remaster",
                FranchiseName = "Doom",
                IgdbFranchiseId = 42
            };

            var snapshot = source.CreateHydrationSnapshot();
            var target = new Game();
            target.ApplyHydrationSnapshot(snapshot);

            Assert.Equal(source.IgdbId, snapshot.IgdbId);
            Assert.Equal(source.OriginalReleaseDate, snapshot.OriginalReleaseDate);
            Assert.Equal(source.OriginalGameName, snapshot.OriginalGameName);
            Assert.Equal(source.IgdbVersionParentId, snapshot.IgdbVersionParentId);
            Assert.Equal(source.IgdbCategory, snapshot.IgdbCategory);
            Assert.Equal(source.IgdbCategoryName, snapshot.IgdbCategoryName);
            Assert.Equal(source.IsRemakeOrRemaster, snapshot.IsRemakeOrRemaster);
            Assert.Equal(source.FranchiseName, snapshot.FranchiseName);
            Assert.Equal(source.IgdbFranchiseId, snapshot.IgdbFranchiseId);
            Assert.Equal(source.IgdbId, target.IgdbId);
            Assert.Equal(source.OriginalReleaseDate, target.OriginalReleaseDate);
            Assert.Equal(source.OriginalGameName, target.OriginalGameName);
            Assert.Equal(source.IgdbVersionParentId, target.IgdbVersionParentId);
            Assert.Equal(source.IgdbCategory, target.IgdbCategory);
            Assert.Equal(source.IgdbCategoryName, target.IgdbCategoryName);
            Assert.Equal(source.IsRemakeOrRemaster, target.IsRemakeOrRemaster);
            Assert.Equal(source.FranchiseName, target.FranchiseName);
            Assert.Equal(source.IgdbFranchiseId, target.IgdbFranchiseId);
        }

        [Fact]
        public void GameJsonSerialization_PreservesIgdbId()
        {
            var game = new Game
            {
                Name = "Need for Speed Rivals",
                Executable = @"E:\Games\Need for SpeedTM Rivals\NFS14.exe",
                FolderLocation = @"E:\Games\Need for SpeedTM Rivals",
                ImportedFrom = "Heuristic Scan",
                SteamID = 1262600,
                IgdbId = 2074
            };

            string json = JsonSerializer.Serialize(game);
            var roundTrip = JsonSerializer.Deserialize<Game>(json);

            Assert.Contains("\"IgdbId\":2074", json);
            Assert.NotNull(roundTrip);
            Assert.Equal(2074, roundTrip!.IgdbId);
            Assert.Equal(1262600, roundTrip.SteamID);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_ExtractsFranchise()
        {
            var service = CreateService((uri, body) =>
            {
                if (uri.Contains("/game_time_to_beats", StringComparison.OrdinalIgnoreCase))
                    return JsonResponse("[]");

                return JsonResponse($$"""
                [{
                  "id": 200,
                  "name": "Half-Life 2",
                  "first_release_date": {{UnixDate(2004, 11, 16)}},
                  "game_type": { "type": "main_game" },
                  "collections": [{ "id": 42, "name": "Half-Life" }]
                }]
                """);
            });

            var game = new Game { IgdbId = 200 };
            await service.PopulateFromIgdbAsync(game);

            Assert.Equal("Half-Life", game.FranchiseName);
            Assert.Equal(42, game.IgdbFranchiseId);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_DlcDoesNotSetIsRemakeOrRemaster()
        {
            var service = CreateService((uri, body) =>
            {
                if (uri.Contains("/game_time_to_beats", StringComparison.OrdinalIgnoreCase))
                    return JsonResponse("[]");

                return JsonResponse($$"""
                [{
                  "id": 300,
                  "name": "Some DLC",
                  "first_release_date": {{UnixDate(2020, 6, 1)}},
                  "game_type": { "type": "dlc_addon" },
                  "version_parent": { "id": 50, "name": "Some Game", "first_release_date": {{UnixDate(2018, 1, 1)}} }
                }]
                """);
            });

            var game = new Game { IgdbId = 300 };
            await service.PopulateFromIgdbAsync(game);

            Assert.False(game.IsRemakeOrRemaster);
            Assert.Null(game.OriginalReleaseDate);
            Assert.Null(game.OriginalGameName);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_StoresFranchiseGames()
        {
            var service = CreateService((uri, body) =>
            {
                if (uri.Contains("/game_time_to_beats", StringComparison.OrdinalIgnoreCase))
                    return JsonResponse("[]");

                if (body.Contains("where collections = (5);", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse($$"""
                    [
                      {
                        "id": 273,
                        "name": "BioShock",
                        "first_release_date": {{UnixDate(2007, 8, 21)}},
                        "game_type": { "type": "main_game" }
                      },
                      {
                        "id": 409710,
                        "name": "BioShock Remastered",
                        "first_release_date": {{UnixDate(2016, 9, 13)}},
                        "game_type": { "type": "remaster" },
                        "version_parent": { "first_release_date": {{UnixDate(2007, 8, 21)}} }
                      }
                    ]
                    """);
                }

                // Main game fetch for IgdbId=273
                return JsonResponse($$"""
                [{
                  "id": 273,
                  "name": "BioShock",
                  "first_release_date": {{UnixDate(2007, 8, 21)}},
                  "game_type": { "type": "main_game" },
                  "collections": [{ "id": 5, "name": "BioShock" }]
                }]
                """);
            });

            var game = new Game { IgdbId = 273 };
            await service.PopulateFromIgdbAsync(game);

            Assert.NotNull(game.FranchiseGames);
            Assert.Equal(2, game.FranchiseGames!.Count);

            var remastered = game.FranchiseGames.First(g => g.Name == "BioShock Remastered");
            Assert.Equal(new DateTime(2007, 8, 21), remastered.OriginalReleaseDate?.Date);
            Assert.Equal("Remaster", remastered.CategoryName);
        }

        [Fact]
        public async Task PopulateFromIgdbAsync_AppliesOfficialWebsiteAndPrefersEsrbRating()
        {
            var service = CreateService((uri, _) =>
            {
                if (!uri.EndsWith("/games", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse("[]");
                }

                return JsonResponse("""
                [{
                  "id": 1274,
                  "name": "SimCity",
                  "game_type": { "type": "Main Game" },
                  "websites": [
                    { "url": "https://example.com/wiki", "type": { "type": "Wikipedia" } },
                    { "url": "https://simcity.example", "type": { "type": "Official Website" } }
                  ],
                  "age_ratings": [
                    { "organization": { "name": "PEGI" }, "rating_category": { "rating": "7" } },
                    { "organization": { "name": "ESRB" }, "rating_category": { "rating": "E10+" } }
                  ]
                }]
                """);
            });
            var game = new Game { Name = "SimCity", IgdbId = 1274 };

            await service.PopulateFromIgdbAsync(game);

            Assert.Equal("https://simcity.example", game.OfficialWebsiteUrl);
            Assert.Equal("ESRB E10+", game.AgeRating);
        }

        [Fact]
        public async Task LookupIgdbIdBySteamIdAsync_ReportsFound()
        {
            var service = CreateService((_, _) => JsonResponse("""[{ "id": 1, "game": 123, "name": "Portal 2" }]"""));

            var result = await service.LookupIgdbIdBySteamIdAsync(620);

            Assert.Equal(IgdbService.IgdbLookupOutcome.Found, result.Outcome);
            Assert.Equal(123, result.IgdbId);
        }

        [Theory]
        [InlineData("""{ "game": 1905, "image_id": "tall", "width": 1200, "height": 1600, "artwork_type": 2 }, { "game": 1905, "image_id": "old", "width": 1920, "height": 1080, "artwork_type": 15 }, { "game": 1905, "image_id": "clean", "width": 3840, "height": 2160, "artwork_type": 2 }""", "clean")]
        [InlineData("""{ "game": 1905, "image_id": "named", "width": 1920, "height": 1080, "artwork_type": 3 }, { "game": 1905, "image_id": "plain", "width": 1920, "height": 1080, "artwork_type": 1 }""", "plain")]
        [InlineData("""{ "game": 1905, "image_id": "tall", "width": 1200, "height": 1600, "artwork_type": 1 }""", "tall")]
        [InlineData("", null)]
        public async Task TheBackground_IsTheBestPictureInLandscape_AndNeverALogo(string artworks, string? expected)
        {
            string? question = null;
            var service = CreateService((url, body) =>
            {
                if (url.EndsWith("/artworks", StringComparison.Ordinal))
                {
                    question = body;
                    return JsonResponse($"[{artworks}]");
                }

                return JsonResponse(url.EndsWith("/games", StringComparison.Ordinal) ? """[{ "id": 1905, "name": "Fortnite" }]""" : "[]");
            });
            var game = new Game { Name = "Fortnite", IgdbId = 1905 };

            await service.PopulateFromIgdbAsync(game);

            Assert.Contains("artwork_type = (2, 1, 3, 15, 4)", question);
            Assert.Equal(expected, Path.GetFileNameWithoutExtension(game.LibraryHeroUrl));
        }

        [Fact]
        public async Task LookupIgdbIdBySteamIdAsync_ReportsNotFound()
        {
            var service = CreateService((_, _) => JsonResponse("[]"));

            var result = await service.LookupIgdbIdBySteamIdAsync(620);

            Assert.Equal(IgdbService.IgdbLookupOutcome.NotFound, result.Outcome);
            Assert.Null(result.IgdbId);
        }

        [Fact]
        public async Task LookupIgdbIdBySteamIdAsync_ReportsFailedWhenIgdbCannotBeAsked()
        {
            var service = CreateService((_, _) => throw new HttpRequestException("offline"));

            var result = await service.LookupIgdbIdBySteamIdAsync(620);

            Assert.Equal(IgdbService.IgdbLookupOutcome.Failed, result.Outcome);
            Assert.True(result.LookupFailed);
            Assert.Null(result.IgdbId);
            Assert.Null(await service.FindIgdbIdBySteamIdAsync(620));
        }

        private static IgdbService CreateService(Func<string, string, HttpResponseMessage> responder, Action? onRequest = null)
        {
            var handler = new DelegateHandler(responder, onRequest);
            return new IgdbService(new HttpClient(handler));
        }

        private static HttpResponseMessage JsonResponse(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json) };

        private static long UnixDate(int year, int month, int day) =>
            new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        /// <summary>
        /// Answers as the endpoints would. The service batches its lookups through IGDB's
        /// multiquery endpoint, so a batch is taken apart here and each query inside it is put
        /// to the responder as the direct call it stands for, then the answers are wrapped the
        /// way IGDB wraps them. The tests keep asserting on the endpoint and query they mean.
        /// </summary>
        private sealed class DelegateHandler : HttpMessageHandler
        {
            private static readonly Regex MultiQueryPart = new(
                @"query (?<endpoint>\w+) ""(?<name>[^""]+)"" \{\n(?<body>.*?)\n\};",
                RegexOptions.Singleline | RegexOptions.Compiled);

            private readonly Func<string, string, HttpResponseMessage> _responder;
            private readonly Action? _onRequest;

            public DelegateHandler(Func<string, string, HttpResponseMessage> responder, Action? onRequest = null)
                => (_responder, _onRequest) = (responder, onRequest);

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                _onRequest?.Invoke();
                string url = request.RequestUri?.ToString() ?? string.Empty;
                string body = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);

                if (!url.EndsWith("/multiquery", StringComparison.Ordinal))
                    return _responder(url, body);

                string baseUrl = url[..^"/multiquery".Length];
                var results = new List<string>();
                foreach (Match part in MultiQueryPart.Matches(body))
                {
                    using HttpResponseMessage response = _responder($"{baseUrl}/{part.Groups["endpoint"].Value}", part.Groups["body"].Value);
                    string result = await response.Content.ReadAsStringAsync(cancellationToken);
                    results.Add($"{{\"name\":\"{part.Groups["name"].Value}\",\"result\":{result}}}");
                }

                return JsonResponse($"[{string.Join(",", results)}]");
            }
        }
    }
}
