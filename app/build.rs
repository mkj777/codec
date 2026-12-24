fn main() {
    let icon = "../Codec.Avalonia/Assets/icon.ico";
    println!("cargo::rerun-if-changed={icon}");
    winresource::WindowsResource::new().set_icon(icon).compile().unwrap();
}
