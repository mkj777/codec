use winresource::{VersionInfo, WindowsResource};

fn main() {
    let icon = "../Codec.Avalonia/Assets/icon.ico";
    println!("cargo::rerun-if-changed={icon}");
    println!("cargo::rerun-if-env-changed=CODEC_VERSION");
    let mut resource = WindowsResource::new();
    resource.set_icon(icon).set("ProductName", "Codec").set("FileDescription", "Codec");
    if let Ok(version) = std::env::var("CODEC_VERSION") {
        let number = version.split(['.', '-', '+']).chain(["0"]).take(3).fold(0, |number, part| number << 16 | part.parse().unwrap_or(0)) << 16;
        resource.set("ProductVersion", &version).set("FileVersion", &version);
        resource.set_version_info(VersionInfo::PRODUCTVERSION, number).set_version_info(VersionInfo::FILEVERSION, number);
    }
    resource.compile().unwrap();
}
