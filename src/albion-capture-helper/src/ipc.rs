use crate::capture::{
    capture_device_label, is_permission_error, spawn_capture, CaptureCounters, CaptureHandle,
};
use crate::protocol::{
    encode_command_result, encode_status, write_all_frame, CommandKind, CommandReader,
    CommandStatus, SessionStatus, MAGIC,
};
use crate::sys::{get_authorized_desktop_uid, get_peer_uid, geteuid};
use std::collections::{HashMap, VecDeque};
use std::fs;
use std::io::{self, ErrorKind, Write};
use std::os::unix::fs::{MetadataExt, PermissionsExt};
use std::os::unix::io::AsRawFd;
use std::os::unix::net::{UnixListener, UnixStream};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{self, SyncSender, TrySendError};
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::Duration;

const MAX_CLIENT_QUEUE: usize = 4096;
const MAX_CACHED_COMMANDS: usize = 256;
const MAX_IPC_CLIENTS: usize = 16;

struct ClientEntry {
    id: u64,
    tx: SyncSender<Vec<u8>>,
}

struct SharedState {
    status: SessionStatus,
    message: String,
    capture: Option<CaptureHandle>,
    counters: Arc<CaptureCounters>,
    clients: Vec<ClientEntry>,
    next_client_id: u64,
    command_cache: HashMap<[u8; 16], (CommandStatus, String)>,
    command_order: VecDeque<[u8; 16]>,
}

impl SharedState {
    fn new() -> Self {
        Self {
            status: SessionStatus::Ready,
            message: "Capture helper is ready.".to_string(),
            capture: None,
            counters: Arc::new(CaptureCounters::new()),
            clients: Vec::new(),
            next_client_id: 1,
            command_cache: HashMap::new(),
            command_order: VecDeque::new(),
        }
    }

    fn broadcast(&mut self, frame: Vec<u8>) {
        self.clients.retain(|client| match client.tx.try_send(frame.clone()) {
            Ok(()) => true,
            Err(TrySendError::Full(_)) => true, // Drop packet for slow client rather than stalling capture
            Err(TrySendError::Disconnected(_)) => false,
        });
    }

    fn set_status(&mut self, status: SessionStatus, message: String) {
        self.status = status;
        self.message = message.clone();
        self.broadcast(encode_status(status, &message));
    }

    fn cache_command_result(&mut self, id: [u8; 16], status: CommandStatus, msg: String) {
        if !self.command_cache.contains_key(&id) {
            self.command_order.push_back(id);
            while self.command_order.len() > MAX_CACHED_COMMANDS {
                if let Some(old) = self.command_order.pop_front() {
                    self.command_cache.remove(&old);
                }
            }
        }
        self.command_cache.insert(id, (status, msg));
    }
}

pub struct IpcServerConfig {
    pub socket_path: PathBuf,
    pub device: Option<String>,
    pub attach_filter: bool,
    pub authorized_uid: Option<u32>,
}

fn prepare_socket_path(socket_path: &Path) -> io::Result<()> {
    let parent = socket_path.parent().ok_or_else(|| {
        io::Error::new(ErrorKind::InvalidInput, "IPC socket needs a parent directory")
    })?;
    if !parent.exists() {
        fs::create_dir_all(parent)?;
        fs::set_permissions(parent, fs::Permissions::from_mode(0o700))?;
    }
    let meta = fs::symlink_metadata(parent)?;
    if meta.file_type().is_symlink() || !meta.is_dir() {
        return Err(io::Error::new(
            ErrorKind::PermissionDenied,
            format!("IPC directory must be a real directory (not a symlink): {}", parent.display()),
        ));
    }
    let expected_uid = unsafe { geteuid() };
    if meta.uid() != expected_uid {
        return Err(io::Error::new(
            ErrorKind::PermissionDenied,
            format!("IPC directory is not owned by uid {expected_uid}: {}", parent.display()),
        ));
    }
    let mode = meta.permissions().mode();
    if (mode & 0o077) != 0 {
        return Err(io::Error::new(
            ErrorKind::PermissionDenied,
            format!("IPC directory must be private (chmod 700): {}", parent.display()),
        ));
    }

    if socket_path.exists() {
        match UnixStream::connect(socket_path) {
            Ok(_) => {
                return Err(io::Error::new(
                    ErrorKind::AddrInUse,
                    format!("Another capture helper is already listening on {}", socket_path.display()),
                ));
            }
            Err(err) if err.kind() == ErrorKind::ConnectionRefused => {
                let _ = fs::remove_file(socket_path);
            }
            Err(_) => {
                return Err(io::Error::new(
                    ErrorKind::AddrInUse,
                    format!("Socket path already exists: {}", socket_path.display()),
                ));
            }
        }
    }

    Ok(())
}

pub fn run_ipc_server(config: IpcServerConfig, shutdown: Arc<AtomicBool>) -> io::Result<()> {
    prepare_socket_path(&config.socket_path)?;
    let listener = UnixListener::bind(&config.socket_path)?;
    fs::set_permissions(&config.socket_path, fs::Permissions::from_mode(0o600))?;
    listener.set_nonblocking(true)?;

    let authorized_uid = config
        .authorized_uid
        .unwrap_or_else(get_authorized_desktop_uid);
    let state = Arc::new(Mutex::new(SharedState::new()));
    let capture_lifecycle = Arc::new(Mutex::new(()));
    let device = Arc::new(config.device);
    let attach_filter = config.attach_filter;

    println!(
        "Capture IPC service (Rust AF_PACKET): {} (SATP v1, uid={authorized_uid})",
        config.socket_path.display()
    );

    // Match the previous LinuxProbe IPC daemon lifecycle: begin packet capture
    // automatically on service startup so the desktop client receives live Albion
    // traffic as soon as it connects.
    let (init_status, init_msg) = {
        let _lifecycle = capture_lifecycle.lock().unwrap();
        start_capture(&state, &device, attach_filter)
    };
    if init_status == CommandStatus::Succeeded {
        println!("{init_msg}");
    } else {
        eprintln!("{init_msg}");
    }

    while !shutdown.load(Ordering::Relaxed) {
        match listener.accept() {
            Ok((stream, _)) => {
                let peer_uid = match get_peer_uid(stream.as_raw_fd()) {
                    Ok(uid) => uid,
                    Err(_) => continue,
                };
                if peer_uid != authorized_uid {
                    continue;
                }

                handle_client(
                    stream,
                    Arc::clone(&state),
                    Arc::clone(&capture_lifecycle),
                    Arc::clone(&device),
                    attach_filter,
                    Arc::clone(&shutdown),
                );
            }
            Err(err) if err.kind() == ErrorKind::WouldBlock => {
                thread::sleep(Duration::from_millis(50));
            }
            Err(err) if err.kind() == ErrorKind::Interrupted => continue,
            Err(err) => {
                eprintln!("IPC accept error: {err}");
                thread::sleep(Duration::from_millis(100));
            }
        }
    }

    // Clean shutdown
    let handle = {
        let mut guard = state.lock().unwrap();
        guard.capture.take()
    };
    if let Some(h) = handle {
        h.stop();
    }
    let _ = fs::remove_file(&config.socket_path);
    Ok(())
}

fn handle_client(
    mut stream: UnixStream,
    state: Arc<Mutex<SharedState>>,
    capture_lifecycle: Arc<Mutex<()>>,
    device: Arc<Option<String>>,
    attach_filter: bool,
    shutdown: Arc<AtomicBool>,
) {
    let _ = stream.set_nonblocking(false);
    let _ = stream.set_write_timeout(Some(Duration::from_secs(5)));
    let _ = stream.set_read_timeout(Some(Duration::from_millis(500)));

    let (tx, rx) = mpsc::sync_channel::<Vec<u8>>(MAX_CLIENT_QUEUE);
    let (client_id, initial_status) = {
        let mut guard = state.lock().unwrap();
        if guard.clients.len() >= MAX_IPC_CLIENTS {
            return;
        }
        let id = guard.next_client_id;
        guard.next_client_id += 1;
        guard.clients.push(ClientEntry { id, tx: tx.clone() });
        let frame = encode_status(guard.status, &guard.message);
        (id, frame)
    };

    if stream.write_all(MAGIC).is_err() || stream.flush().is_err() {
        let mut guard = state.lock().unwrap();
        guard.clients.retain(|c| c.id != client_id);
        return;
    }

    let mut writer_stream = match stream.try_clone() {
        Ok(s) => s,
        Err(_) => {
            let mut guard = state.lock().unwrap();
            guard.clients.retain(|c| c.id != client_id);
            return;
        }
    };

    let _ = tx.try_send(initial_status);
    let client_closed = Arc::new(AtomicBool::new(false));

    // Writer thread
    let state_for_writer = Arc::clone(&state);
    let closed_for_writer = Arc::clone(&client_closed);
    if thread::Builder::new()
        .name(format!("ipc-writer-{client_id}"))
        .spawn(move || {
            for frame in rx {
                if write_all_frame(&mut writer_stream, &frame).is_err() {
                    break;
                }
            }
            closed_for_writer.store(true, Ordering::Relaxed);
            let mut guard = state_for_writer.lock().unwrap();
            guard.clients.retain(|c| c.id != client_id);
        })
        .is_err()
    {
        let mut guard = state.lock().unwrap();
        guard.clients.retain(|c| c.id != client_id);
        return;
    }

    // Reader thread for client commands
    let state_for_reader = Arc::clone(&state);
    let closed_for_reader = Arc::clone(&client_closed);
    if thread::Builder::new()
        .name(format!("ipc-reader-{client_id}"))
        .spawn(move || {
            let mut cmd_reader = CommandReader::new();
            while !shutdown.load(Ordering::Relaxed) && !closed_for_reader.load(Ordering::Relaxed) {
                match cmd_reader.read_command(&mut stream) {
                    Ok(Some(cmd)) => {
                        let (res_status, res_msg) = execute_command(
                            &state_for_reader,
                            &capture_lifecycle,
                            cmd.command_id,
                            cmd.kind,
                            &device,
                            attach_filter,
                        );
                        let frame = encode_command_result(cmd.command_id, res_status, &res_msg);
                        if tx.send(frame).is_err() {
                            break;
                        }
                    }
                    Ok(None) => break,
                    Err(err)
                        if matches!(
                            err.kind(),
                            ErrorKind::WouldBlock | ErrorKind::TimedOut | ErrorKind::Interrupted
                        ) =>
                    {
                        continue;
                    }
                    Err(_) => break,
                }
            }
            closed_for_reader.store(true, Ordering::Relaxed);
            let mut guard = state_for_reader.lock().unwrap();
            guard.clients.retain(|c| c.id != client_id);
        })
        .is_err()
    {
        client_closed.store(true, Ordering::Relaxed);
        let mut guard = state.lock().unwrap();
        guard.clients.retain(|c| c.id != client_id);
    }
}

fn start_capture(
    state: &Arc<Mutex<SharedState>>,
    device: &Option<String>,
    attach_filter: bool,
) -> (CommandStatus, String) {
    let stale_handle = {
        let mut guard = state.lock().unwrap();
        if guard.capture.as_ref().is_some_and(|h| h.is_finished()) {
            guard.capture.take()
        } else {
            None
        }
    };
    drop(stale_handle);

    let mut guard = state.lock().unwrap();
    if guard.capture.is_some() {
        return (
            CommandStatus::Rejected,
            "Capture is already running.".to_string(),
        );
    }

    let counters = Arc::new(CaptureCounters::new());
    guard.counters = Arc::clone(&counters);
    guard.set_status(SessionStatus::Connecting, "Capture is starting.".to_string());

    let state_for_frames = Arc::clone(state);
    let state_for_status = Arc::clone(state);
    match spawn_capture(
        device.clone(),
        attach_filter,
        counters,
        move |frame| {
            if let Ok(mut g) = state_for_frames.lock() {
                g.broadcast(frame);
            }
        },
        move |status, msg| {
            if let Ok(mut g) = state_for_status.lock() {
                g.set_status(status, msg);
            }
        },
    ) {
        Ok(handle) => {
            let label = capture_device_label(device.as_deref());
            guard.capture = Some(handle);
            guard.set_status(
                SessionStatus::Capturing,
                format!("Capturing on device '{label}' (AF_PACKET)."),
            );
            (CommandStatus::Succeeded, "Capture started.".to_string())
        }
        Err(err) => {
            let status = if is_permission_error(&err) {
                SessionStatus::PermissionDenied
            } else {
                SessionStatus::Faulted
            };
            let msg = if status == SessionStatus::PermissionDenied {
                "Capture permission denied. Ensure CAP_NET_RAW is granted on the capture helper."
                    .to_string()
            } else {
                format!("Could not start capture: {err}")
            };
            guard.set_status(status, msg.clone());
            (CommandStatus::Failed, msg)
        }
    }
}

fn execute_command(
    state: &Arc<Mutex<SharedState>>,
    capture_lifecycle: &Arc<Mutex<()>>,
    command_id: [u8; 16],
    kind: CommandKind,
    device: &Option<String>,
    attach_filter: bool,
) -> (CommandStatus, String) {
    let _lifecycle = capture_lifecycle.lock().unwrap();
    {
        let guard = state.lock().unwrap();
        if let Some(cached) = guard.command_cache.get(&command_id) {
            return cached.clone();
        }
    }

    match kind {
        CommandKind::StartCapture => {
            let res = start_capture(state, device, attach_filter);
            let mut guard = state.lock().unwrap();
            guard.cache_command_result(command_id, res.0, res.1.clone());
            res
        }
        CommandKind::StopCapture => {
            let handle = {
                let mut guard = state.lock().unwrap();
                if guard.capture.is_none() {
                    let res = (CommandStatus::Succeeded, "Capture is already stopped.".to_string());
                    guard.cache_command_result(command_id, res.0, res.1.clone());
                    return res;
                }
                guard.capture.take()
            };

            if let Some(h) = handle {
                h.stop();
            }

            let mut guard = state.lock().unwrap();
            let res = (CommandStatus::Succeeded, "Capture stopped.".to_string());
            guard.cache_command_result(command_id, res.0, res.1.clone());
            res
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::protocol::MSG_STATUS;
    use std::io::Read;

    #[test]
    fn ipc_server_auto_starts_capture_on_launch() {
        let dir = std::env::temp_dir().join(format!(
            "sat-ipc-autostart-{}",
            crate::sys::now_unix_ms()
        ));
        fs::create_dir_all(&dir).unwrap();
        fs::set_permissions(&dir, fs::Permissions::from_mode(0o700)).unwrap();
        let sock_path = dir.join("capture-v2.sock");
        let shutdown = Arc::new(AtomicBool::new(false));
        let shutdown_server = Arc::clone(&shutdown);
        let sock_for_server = sock_path.clone();

        let handle = thread::spawn(move || {
            let _ = run_ipc_server(
                IpcServerConfig {
                    socket_path: sock_for_server,
                    device: Some("any".to_string()),
                    attach_filter: true,
                    authorized_uid: None,
                },
                shutdown_server,
            );
        });

        for _ in 0..80 {
            if sock_path.exists() {
                break;
            }
            thread::sleep(Duration::from_millis(25));
        }
        assert!(sock_path.exists(), "IPC socket should be created");

        let mut client = UnixStream::connect(&sock_path).unwrap();
        client
            .set_read_timeout(Some(Duration::from_secs(2)))
            .unwrap();

        let mut magic = [0u8; 4];
        client.read_exact(&mut magic).unwrap();
        assert_eq!(&magic, MAGIC);

        let mut hdr = [0u8; 5];
        client.read_exact(&mut hdr).unwrap();
        assert_eq!(hdr[0], MSG_STATUS);
        let len = u32::from_le_bytes([hdr[1], hdr[2], hdr[3], hdr[4]]) as usize;
        let mut payload = vec![0u8; len];
        client.read_exact(&mut payload).unwrap();

        let initial_status = payload[0];
        assert!(
            initial_status == SessionStatus::Capturing as u8
                || initial_status == SessionStatus::PermissionDenied as u8,
            "expected helper to auto-start capture (Capturing or PermissionDenied), got status byte {initial_status}"
        );

        shutdown.store(true, Ordering::SeqCst);
        let _ = handle.join();
        let _ = fs::remove_dir_all(&dir);
    }
}
