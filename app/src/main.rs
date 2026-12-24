#![windows_subsystem = "windows"]

use std::path::{Path, PathBuf};
use std::rc::Rc;

/// The interface and the sample library: next to the program when it was copied somewhere, else from the repository.
fn folders() -> (PathBuf, PathBuf) {
    let program = std::env::current_exe().unwrap_or_default();
    let beside = program.parent().unwrap_or(Path::new("."));
    if beside.join("ui/app.js").exists() {
        return (beside.join("ui"), beside.join("demo"));
    }
    let repository = Path::new(env!("CARGO_MANIFEST_DIR")).join("..");
    (repository.join("ui/dist"), repository.join("demo"))
}

fn main() {
    let (interface, demo) = folders();
    shell::run(shell::Config {
        title: "Codec",
        size: (1280.0, 760.0),
        min_size: (980.0, 620.0),
        background: [0x20, 0x20, 0x20],
        fonts: vec![
            include_bytes!("../../Codec.Avalonia/Assets/fonts/Nunito-Medium.ttf"),
            include_bytes!("../../Codec.Avalonia/Assets/fonts/Nunito-SemiBold.ttf"),
            include_bytes!("../../Codec.Avalonia/Assets/fonts/Nunito-Bold.ttf"),
        ],
        interface: shell::Interface::Folder(interface),
        pictures: demo.clone(),
        picture_copies: demo.join("copies"),
        invoke: Rc::new(move |name, _| match name {
            "library" => {
                let file = std::env::var("CODEC_DEMO").unwrap_or("library.json".into());
                std::fs::read_to_string(demo.join(file)).ok()
            }
            _ => None,
        }),
    });
}
