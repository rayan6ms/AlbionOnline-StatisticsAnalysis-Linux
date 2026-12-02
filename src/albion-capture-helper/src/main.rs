mod bpf;
mod capture;
mod defrag;
mod ipc;
mod protocol;
mod sys;

use crate::capture::list_network_devices;
use crate::ipc::{run_ipc_server, IpcServerConfig};
use crate::sys::{ignore_sigpipe, signal, SIGINT, SIGTERM};
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;

static SHUTDOWN_FLAG: AtomicBool = AtomicBool::new(false);

extern "C" fn handle_termination_signal(_sig: i32) {
    SHUTDOWN_FLAG.store(true, Ordering::SeqCst);
}

fn install_signal_handlers() {
    ignore_sigpipe();
    unsafe {
        let _ = signal(SIGINT, handle_termination_signal as *const () as usize);
        let _ = signal(SIGTERM, handle_termination_signal as *const () as usize);
    }
}

fn print_help() {
    println!("albion-capture-helper {} (Linux AF_PACKET raw-UDP daemon)", env!("CARGO_PKG_VERSION"));
    println!("Usage:");
    println!("  StatisticsAnalysisTool.LinuxProbe --ipc-service --ipc-socket <path> [options]");
    println!("  StatisticsAnalysisTool.LinuxProbe --list-devices");
    println!("Options:");
    println!("  --ipc-service            Run as Unix-domain socket capture daemon (SATP v1)");
    println!("  --ipc-socket <path>      Unix socket path");
    println!("  --device <name>          Network interface name or 'any' (default: any)");
    println!("  --albion-filter          Attach kernel BPF filter for Albion UDP ports & fragments");
    println!("  --list-devices           List available Linux network interfaces");
    println!("  --version                Print version and exit");
    println!("  --help                   Show this help");
}

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let mut ipc_service = false;
    let mut list_devices = false;
    let mut ipc_socket: Option<PathBuf> = None;
    let mut device: Option<String> = None;
    let mut attach_filter = true;

    let mut i = 0;
    while i < args.len() {
        match args[i].as_str() {
            "--help" | "-h" => {
                print_help();
                return;
            }
            "--version" => {
                println!("{}", env!("CARGO_PKG_VERSION"));
                return;
            }
            "--list-devices" => {
                list_devices = true;
            }
            "--ipc-service" => {
                ipc_service = true;
            }
            "--albion-filter" => {
                attach_filter = true;
            }
            "--no-filter" => {
                attach_filter = false;
            }
            "--ipc-socket" if i + 1 < args.len() => {
                i += 1;
                ipc_socket = Some(PathBuf::from(&args[i]));
            }
            "--device" if i + 1 < args.len() => {
                i += 1;
                device = Some(args[i].clone());
            }
            // Compatibility flags accepted by legacy systemd/CLI invocations (no-op in raw-UDP daemon)
            "--summary-only" => {}
            "--snapshot-json" | "--snapshot-interval" | "--ipc-interval" | "--filter" | "--duration"
                if i + 1 < args.len() =>
            {
                i += 1;
            }
            _ => {}
        }
        i += 1;
    }

    if list_devices {
        for (idx, name) in list_network_devices().iter().enumerate() {
            println!("[{idx}] {name}");
        }
        return;
    }

    if !ipc_service {
        print_help();
        return;
    }

    let Some(socket_path) = ipc_socket else {
        eprintln!("--ipc-service requires --ipc-socket <path>.");
        std::process::exit(2);
    };

    install_signal_handlers();

    let shutdown = Arc::new(AtomicBool::new(false));
    let shutdown_watcher = Arc::clone(&shutdown);
    std::thread::spawn(move || {
        while !SHUTDOWN_FLAG.load(Ordering::Relaxed) {
            std::thread::sleep(std::time::Duration::from_millis(50));
        }
        shutdown_watcher.store(true, Ordering::SeqCst);
    });

    let config = IpcServerConfig {
        socket_path,
        device,
        attach_filter,
        authorized_uid: None,
    };

    if let Err(err) = run_ipc_server(config, shutdown) {
        eprintln!("Capture IPC server failed: {err}");
        std::process::exit(1);
    }
}
