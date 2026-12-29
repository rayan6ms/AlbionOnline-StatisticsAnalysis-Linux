#!/usr/bin/env bash

prepare_linux_libpcap_environment() {
  if [[ "$(uname -s)" != "Linux" ]]; then
    return
  fi

  local system_libpcap
  system_libpcap="$(
    ldconfig -p 2>/dev/null \
      | awk '$1 ~ /^libpcap\.so\.[0-9]/ && !found { found = $NF } END { if (found) print found }'
  )"

  if [[ -z "$system_libpcap" ]]; then
    for candidate in \
      /lib64/libpcap.so.1 \
      /usr/lib64/libpcap.so.1 \
      /usr/lib/libpcap.so.1 \
      /usr/lib/x86_64-linux-gnu/libpcap.so.0.8 \
      /lib/x86_64-linux-gnu/libpcap.so.0.8 \
      /usr/lib/aarch64-linux-gnu/libpcap.so.0.8; do
      if [[ -e "$candidate" ]]; then
        system_libpcap="$candidate"
        break
      fi
    done
  fi

  if [[ -z "$system_libpcap" ]]; then
    echo "libpcap runtime library was not found." >&2
    echo "Install libpcap on Fedora, or libpcap0.8 on Debian/Ubuntu." >&2
    return 1
  fi

  local application_runtime_root
  if [[ -n "${XDG_RUNTIME_DIR:-}" ]]; then
    application_runtime_root="$XDG_RUNTIME_DIR/albion-statistics-analysis"
  else
    application_runtime_root="/tmp/albion-statistics-analysis-${USER:-user}"
  fi

  if ! mkdir -p "$application_runtime_root" 2>/dev/null; then
    application_runtime_root="/tmp/albion-statistics-analysis-${USER:-user}"
    mkdir -p "$application_runtime_root"
  fi

  chmod 700 "$application_runtime_root"

  local runtime_root
  runtime_root="$application_runtime_root/native"
  mkdir -p "$runtime_root"
  chmod 700 "$runtime_root"

  ln -sfn "$system_libpcap" "$runtime_root/libpcap.so"
  export ALBION_LINUX_LIBPCAP_PATH="$system_libpcap"
  export LD_LIBRARY_PATH="$runtime_root${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
}

link_linux_libpcap_output() {
  local output_root="$1"

  if [[ -z "${ALBION_LINUX_LIBPCAP_PATH:-}" ]]; then
    prepare_linux_libpcap_environment
  fi

  mkdir -p "$output_root/runtimes/linux-x64/lib/net7.0"
  ln -sfn "$ALBION_LINUX_LIBPCAP_PATH" "$output_root/libpcap.so"
  ln -sfn "$ALBION_LINUX_LIBPCAP_PATH" "$output_root/runtimes/linux-x64/lib/net7.0/libpcap.so"
}
