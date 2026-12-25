#!/usr/bin/env bash
# 构建 Android APK（需要 x86_64 宿主机 + .NET Android workload + NDK）。
#
# aarch64 环境跑不了官方 aapt2（x86-64 ELF），脚本会在架构检查处退出并说明步骤。
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
NANOFISH="$(cd "$ROOT/../NanoFish" && pwd)"
ANDROID_HOME="${ANDROID_HOME:-/opt/android-sdk}"
NDK_VERSION="${NDK_VERSION:-26.1.10909125}"
DOTNET="${DOTNET:-/opt/dotnet-ms/dotnet}"
[[ -x "$DOTNET" ]] || DOTNET="$(command -v dotnet || true)"

if [[ "$(uname -m)" != "x86_64" ]]; then
  cat >&2 <<MSG
错误：当前宿主是 $(uname -m)，Android 官方工具链只提供 x86_64 版本：
  - build-tools/aapt2 是 ELF x86-64
  - NDK clang 只提供 linux-x86_64 预编译
因此本机无法生成 APK。请在 x86_64 Linux / WSL2 / macOS 上运行本脚本。

需要准备：
  dotnet workload install android
  sdkmanager "platform-tools" "platforms;android-34" "build-tools;34.0.0" "ndk;$NDK_VERSION"
  cargo install cargo-ndk
MSG
  exit 1
fi

echo "==> 交叉编译 Rust 引擎 (arm64-v8a，含 audio)"
# 统一走 NanoFish 自己的脚本：--no-default-features + 显式 --audio，
# 不要在这里另写一套 cargo ndk（两边约定会分叉）。
bash "$NANOFISH/scripts/build-android-engine.sh" --audio

WATERMARK_ARGS=(-p:TextWatermark=true)   # 默认带水印；no_watermark 关闭
for arg in "$@"; do
  case "$arg" in
    text_watermark) WATERMARK_ARGS=(-p:TextWatermark=true) ;;
    no_watermark) WATERMARK_ARGS=(-p:TextWatermark=false) ;;
    *) echo "用法: $0 [text_watermark|no_watermark]" >&2; exit 2 ;;
  esac
done

echo "==> 发布 APK"
"$DOTNET" publish "$ROOT/src/ColorfulVoice.Android/ColorfulVoice.Android.csproj" \
  -c Release -f net10.0-android \
  -p:AndroidSdkDirectory="$ANDROID_HOME" \
  -p:AndroidNdkDirectory="$ANDROID_HOME/ndk/$NDK_VERSION" \
  -p:RunAOTCompilation=false -p:AndroidEnableProfiledAot=false \
  "${WATERMARK_ARGS[@]}"

echo "APK 输出目录：bin/Release/net10.0-android/publish/"
