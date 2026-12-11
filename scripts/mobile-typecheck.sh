#!/usr/bin/env bash
# Type-checks the Android and iOS heads on any OS with the .NET SDK, without the mobile workloads, a JDK, the
# Android SDK, macOS or Xcode: their C# sources are compiled against the platform reference assemblies with warnings
# as errors and the platform-compatibility analyzer (CA1416) at each head's minimum OS version.
# It does not build an APK, AAB or IPA: that needs the real heads and their workloads.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 AVALONIA_TELEMETRY_OPTOUT=1
dotnet build "$here/mobile-typecheck/android/AndroidTypeCheck.csproj" -c Release "$@"
dotnet build "$here/mobile-typecheck/ios/IosTypeCheck.csproj" -c Release "$@"
