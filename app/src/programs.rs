use std::path::{Path, PathBuf};

use windows::Win32::Foundation::CloseHandle;
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, PROCESSENTRY32W, Process32FirstW, Process32NextW, TH32CS_SNAPPROCESS,
};
use windows::Win32::System::Threading::{OpenProcess, PROCESS_NAME_WIN32, PROCESS_QUERY_LIMITED_INFORMATION, QueryFullProcessImageNameW};
use windows::core::PWSTR;

/// Asks for every running program, by its number and the name of its file, until one is meant.
fn any(mut is_meant: impl FnMut(u32, &str) -> bool) -> bool {
    let Ok(all) = (unsafe { CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) }) else { return false };
    let mut process = PROCESSENTRY32W { dwSize: size_of::<PROCESSENTRY32W>() as u32, ..Default::default() };
    let mut more = unsafe { Process32FirstW(all, &mut process) };
    let mut found = false;
    while more.is_ok() && !found {
        let end = process.szExeFile.iter().position(|&unit| unit == 0).unwrap_or(process.szExeFile.len());
        found = is_meant(process.th32ProcessID, &String::from_utf16_lossy(&process.szExeFile[..end]));
        more = unsafe { Process32NextW(all, &mut process) };
    }
    let _ = unsafe { CloseHandle(all) };
    found
}

pub fn is_running(names: &[&str]) -> bool {
    any(|_, name| names.iter().any(|program| name.eq_ignore_ascii_case(program)))
}

/// Whether a program from this folder runs, wherever it lies inside.
pub fn runs_from(folder: &Path) -> bool {
    any(|process, _| path_of(process).is_some_and(|path| lies_in(&path, folder)))
}

fn lies_in(path: &Path, folder: &Path) -> bool {
    let parts = |path: &Path| path.components().map(|part| part.as_os_str().to_string_lossy().to_lowercase()).collect::<Vec<_>>();
    let folder = parts(folder);
    !folder.is_empty() && parts(path).starts_with(&folder)
}

pub fn path_of(process: u32) -> Option<PathBuf> {
    let mut path = [0; 1024];
    let mut length = path.len() as u32;
    unsafe {
        let handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process).ok()?;
        let read = QueryFullProcessImageNameW(handle, PROCESS_NAME_WIN32, PWSTR(path.as_mut_ptr()), &mut length);
        let _ = CloseHandle(handle);
        read.ok()?;
    }
    Some(String::from_utf16_lossy(&path[..length as usize]).into())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_running_program_is_found_by_its_name_and_by_any_folder_around_it() {
        let program = std::env::current_exe().unwrap();
        let name = program.file_name().unwrap().to_str().unwrap().to_uppercase();
        assert!(is_running(&["no such program.exe", &name]));
        assert!(runs_from(program.parent().unwrap().parent().unwrap()));
        assert!(!runs_from(&program.with_file_name("no such folder")));
    }

    #[test]
    fn a_folder_whose_name_only_begins_the_same_is_another_one() {
        let program = Path::new("D:\\Games\\Otter 2\\bin\\otter.exe");
        assert!(lies_in(program, Path::new("d:/games/otter 2/")));
        assert!(!lies_in(program, Path::new("D:\\Games\\Otter")));
        assert!(!lies_in(program, Path::new("")));
    }
}
