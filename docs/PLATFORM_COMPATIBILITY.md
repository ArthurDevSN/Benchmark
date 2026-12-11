# Matriz de compatibilidade por plataforma

Legenda de **status de validação** (honesta — nada é declarado validado sem execução):

| Símbolo | Significado |
|---|---|
| ✅ | Implementado e **executado** neste repositório (Linux x64, VM KVM sem GPU, sem sensores térmicos) |
| 🟢 | Implementado, compila no mesmo TFM, **não executado em hardware real desta plataforma** |
| 🟡 | Implementado parcialmente ou dependente de hardware/driver específico |
| ⛔ | Não suportado pela plataforma (restrição de API, sandbox ou permissão) — o app detecta e explica |
| 🔜 | Planejado (ver ROADMAP.md) |

Arquiteturas-alvo: Windows x64/ARM64 · macOS x64/ARM64 (Apple Silicon) · Linux x64/ARM64 · Android ARM64/x64 · iOS ARM64.

## 1. Benchmarks

| Funcionalidade | Windows | macOS | Linux | Android | iOS | Observações |
|---|---|---|---|---|---|---|
| CPU portável (ST/MT, 12 workloads) | 🟢 | 🟢 | ✅ | 🟢 | 🟢 | Código C# idêntico em todas as plataformas |
| CPU SSE/AVX/AVX2/AVX-512 | 🟢 | 🟢 (Intel) | ✅ (AVX-512 no host de teste) | ⛔ (ARM) / 🟢 x64 emulador | ⛔ | Detecção via `System.Runtime.Intrinsics` |
| CPU NEON (AdvSimd) / AES / SHA ARMv8 | 🟢 ARM64 | 🟢 Apple Silicon | 🟢 ARM64 | 🟢 | 🟢 | Não executado (host x64) |
| Afinidade de threads | 🟢 `SetThreadAffinityMask` | ⛔ sem API pública de afinidade | ✅ `sched_setaffinity` | 🟡 permitido pelo kernel, sujeito a cpuset | ⛔ | Desligado por padrão |
| Memória: banda/latência/cache/aleatório | 🟢 | 🟢 | ✅ | 🟢 | 🟢 | Buffers nativos alinhados |
| Memória: integridade (padrões) | 🟢 | 🟢 | ✅ | 🟢 | 🟢 | Apenas memória alocada pelo app |
| Armazenamento: I/O direto | 🟢 `FILE_FLAG_NO_BUFFERING` | 🟢 `F_NOCACHE` | ✅ `O_DIRECT` | 🟢 `O_DIRECT` | 🟢 `F_NOCACHE` | Fallback bufferizado + aviso |
| Armazenamento: seq/aleatório/QD/IOPS/latência | 🟢 | 🟢 | ✅ | 🟢 | 🟢 | Somente arquivos temporários próprios |
| GPU OpenGL 3.3+ (7 cenas 2D/3D) | 🟢 WGL (janela oculta) | 🟢 CGL (GL 4.1 *core*) | ✅ EGL — **executado só com llvmpipe (software)**: GL 4.5 *core* | — (usa GLES) | ⛔ Metal 🔜 | Nenhum driver de GPU de hardware foi exercitado; WGL/CGL só compilam |
| GPU OpenGL ES 3.0+ | ⛔ (drivers Windows não expõem GLES) | ⛔ | ✅ EGL (llvmpipe, GLES 3.2) | 🟢 EGL (não executado) | ⛔ (GLES depreciado) | Todos os shaders compilados e validados em GLES 3.2 aqui |
| GPU compute (GL 4.3 / GLES 3.1) | 🟢 | ⛔ (GL 4.1 sem compute; Metal 🔜) | ✅ (llvmpipe) | 🟢 se GLES 3.1 | ⛔ | N-body validado contra FP64 em CPU; banda validada por padrão |
| GPU tesselação (GL 4.0 / GLES 3.2) | 🟢 | 🟢 | ✅ (llvmpipe) | 🟢 se GLES 3.2 | ⛔ | Lotes de ≤16 384 vértices gerados por *draw* (ver ARCHITECTURE §8) |
| GPU transferência host↔GPU | 🟢 | 🟢 | ✅ (llvmpipe) | 🟢 | ⛔ | Informativo (sem pontuação) |
| GPU em renderizador por software | detectado (WARP/GDI Generic) 🟢 | detectado (Apple Software Renderer) 🟢 | ✅ detectado (`EGL_MESA_device_software` + "llvmpipe") | detectado (SwiftShader no emulador) 🟢 | — | **Não roda por padrão**; com `--allow-software-renderer` roda, é marcado e nunca pontuado |
| Vulkan | 🔜 (detecção ✅) | 🔜 (MoltenVK) | 🔜 (detecção ✅) | 🔜 | ⛔/MoltenVK | Ver ROADMAP |
| Direct3D 11/12 | 🔜 (detecção 🟢) | ⛔ | ⛔ | ⛔ | ⛔ | |
| Metal | ⛔ | 🔜 (detecção 🟢) | ⛔ | ⛔ | 🔜 (detecção 🟢) | |
| Ray tracing por hardware | 🔜 (detecção D3D12 🟢) | 🔜 (detecção Metal 🟢) | 🔜 | 🔜 | 🔜 | Teste "ray tracing em compute" disponível onde há compute (sem RT cores) |
| Resoluções offscreen 720p–8K | 🔜 | 🔜 | 🔜 | 🔜 (limitado por memória) | ⛔ | Limite por `GL_MAX_RENDERBUFFER_SIZE` e memória |
| Estresse CPU / memória / combinado | 🟢 | 🟢 | ✅ (sem sensores: limite de 10 min) | 🟢 (limites móveis) | 🟢 (limites móveis) | O combinado inclui a GPU quando há carga de GPU disponível; senão roda sem ela, com aviso explícito |
| Estresse GPU | 🟢 | 🟢 | ✅ (llvmpipe, só com `--allow-software-renderer`) | 🟢 | ⛔ | Cena com sombras contínua; quadro de validação comparado bit a bit a cada 240 quadros / 10 s |

## 2. Identificação de hardware

| Dado | Windows | macOS | Linux | Android | iOS |
|---|---|---|---|---|---|
| CPU modelo/fabricante | CPUID + registro + WMI 🟢 | `sysctl machdep.cpu.brand_string` 🟢 | CPUID + `/proc/cpuinfo` ✅ | `/proc/cpuinfo`, `Build.SOC_*` 🟢 | `hw.machine` 🟢 (sem nome comercial do SoC) |
| Núcleos físicos/lógicos | `GetLogicalProcessorInformationEx` 🟢 | `hw.physicalcpu/logicalcpu`, perflevels 🟢 | `/sys/.../topology` ✅ | `/sys/.../topology` 🟢 | `hw.physicalcpu` 🟢 |
| Frequência base/máx/atual | `CallNtPowerInformation` 🟢 | Intel: `hw.cpufrequency` 🟢; Apple Silicon ⛔ | cpufreq ✅ (ausente em VMs) | cpufreq 🟡 | ⛔ |
| Cache L1/L2/L3 | `GetLogicalProcessorInformationEx` 🟢 | `sysctl hw.*cachesize` 🟢 | `/sys/.../cache` ✅ | `/sys/.../cache` 🟡 | `sysctl` 🟡 |
| Instruções suportadas | runtime + CPUID 🟢 | runtime + `hw.optional.*` 🟢 | runtime + flags ✅ | runtime 🟢 | runtime 🟢 |
| GPU modelo/VRAM/driver | DXGI + WMI 🟢 | Metal (`MTLDevice`) 🟢 | DRM sysfs ✅ (executado; nenhum dispositivo DRM nesta VM) + NVML 🟡; renderer/versão GL do contexto real em `info` ✅ | GL_RENDERER via EGL 🟢 | Metal 🟢 |
| GPU integrada/dedicada | D3D12 UMA / DXGI 🟢 | `hasUnifiedMemory` 🟢 | heurística (boot_vga/fabricante) 🟡 | integrada (SoC) 🟢 | integrada 🟢 |
| RAM total/disponível | `GlobalMemoryStatusEx` 🟢 | `hw.memsize` + `host_statistics64` 🟢 | `/proc/meminfo` ✅ | `ActivityManager.MemoryInfo` 🟢 | `os_proc_available_memory` 🟢 |
| RAM tipo/frequência/módulos | WMI `Win32_PhysicalMemory` 🟢 | `system_profiler` 🟡 | ⛔ sem root (DMI) | ⛔ | ⛔ |
| Armazenamento tipo/interface | `MSFT_PhysicalDisk` 🟢 | `diskutil`/`system_profiler` 🟡 | sysfs ✅ (virtio detectado) | sysfs 🟡 | ⛔ (sandbox) |
| SMART/temperatura do disco | ⛔ sem admin | `system_profiler` (status SMART) 🟡 | NVMe hwmon 🟡 / SMART ⛔ sem root | ⛔ | ⛔ |
| Placa-mãe/BIOS/UEFI | WMI + `GetFirmwareType` 🟢 | modelo `hw.model` 🟢 | `/sys/class/dmi/id` 🟡 (ausente em VMs) | ⛔ | ⛔ |
| Tela/taxa de atualização | `EnumDisplaySettings` 🟢 | CoreGraphics (`CGDisplay*`) 🟢 | conectores DRM + EDID 🟡 (sem saídas nesta VM) | `Display` 🔜 | `UIScreen` 🔜 |
| Bateria/modo de energia | `GetSystemPowerStatus`, overlay de energia 🟢 | `pmset`/low power 🟢 | `power_supply`, `platform_profile` 🟡 (código executado; ausentes nesta VM) | `BatteryManager`, `PowerManager` 🔜 | `UIDevice`, low power 🔜 |
| Tempo de atividade | `GetTickCount64` 🟢 | `kern.boottime` 🟢 | `/proc/uptime` ✅ | `/proc/uptime` 🟢 | `kern.boottime` 🟢 |

## 3. Sensores em tempo real

| Sensor | Windows | macOS | Linux | Android | iOS |
|---|---|---|---|---|---|
| Uso CPU total/por núcleo | PDH 🟢 | `host_processor_info` 🟢 | `/proc/stat` ✅ | ⛔ (`/proc/stat` bloqueado desde Android 8; só processo próprio) | `host_processor_info` 🟡 |
| Frequência CPU | `CallNtPowerInformation` 🟢 | ⛔ Apple Silicon | cpufreq 🟡 | cpufreq 🟡 | ⛔ |
| Temperatura CPU | PDH *Thermal Zone* 🟡 | ⛔ (somente APIs privadas) — usa estado térmico | hwmon/thermal 🟡 (código executado; esta VM não expõe sensores) | `getThermalHeadroom` 🔜 | ⛔ — usa estado térmico |
| Estado térmico do SO | — | `NSProcessInfo.thermalState` 🟢 | — | `PowerManager.currentThermalStatus` 🟢 | `thermalState` 🟢 |
| GPU uso/frequência/temperatura/potência | PDH GPU Engine 🟢 + NVML 🟡 | ⛔ | NVML 🟡 / amdgpu sysfs 🟡 | ⛔ | ⛔ |
| RAM / VRAM | ✅/DXGI 🟢 | 🟢 / ⛔ | ✅ / NVML·amdgpu 🟡 | 🟢 / ⛔ | 🟢 / ⛔ |
| Atividade de disco | PDH 🟢 | ⛔ 🔜 (IOKit) | `/proc/diskstats` ✅ | ⛔ | ⛔ |
| Consumo energético | ⛔ sem driver | ⛔ (powermetrics exige sudo) | RAPL 🟡 (exige root desde 2020) / bateria `power_now` 🟡 | `BATTERY_PROPERTY_CURRENT_NOW` 🟡 | ⛔ |
| FPS / frame time | 🔜 (do próprio benchmark) | 🔜 | 🔜 | 🔜 | — |

## 4. Distribuição

| Formato | Plataforma | Status |
|---|---|---|
| Self-contained single-file (x64/ARM64) | Windows, macOS, Linux | 🔜 ainda não gerado (tarefa 11) |
| `.deb` | Linux | 🔜 |
| AppImage | Linux | 🔜 (requer `appimagetool`) |
| MSI (WiX) / ZIP | Windows | 🔜 (somente em CI Windows) |
| `.app` + DMG | macOS | 🔜 (requer macOS) |
| APK / AAB | Android | 🔜 (workload Android indisponível no SDK source-built e hosts bloqueados aqui; somente em CI) |
| IPA | iOS | 🔜 exige assinatura/provisionamento e macOS + Xcode |

## 5. Aplicação (independente de plataforma)

| Funcionalidade | Status | Observações |
|---|---|---|
| Orquestração (progresso, ETA, cancelamento, limpeza) | ✅ Linux | Ctrl+C testado durante armazenamento e estresse: código 130, arquivos temporários removidos |
| Histórico SQLite (WAL, migração, filtros, exclusão) | ✅ Linux | `PRAGMA journal_mode` = `wal` verificado |
| Exportação JSON / CSV / HTML / PDF | ✅ Linux | PDF verificado com `qpdf --check` e renderizado; HTML renderizado no Chromium (claro/escuro) |
| Importação com verificação de integridade | ✅ Linux | Arquivo adulterado recusado (código 5); hash preservado no ciclo exportar → importar → exportar |
| Comparação e detecção de regressão | ✅ Linux | Regressão só é sinalizada acima de max(5 %, 3 × CV) |
| CLI (`info`, `run`, `stress`, `compare`, `history`, `import`, `monitor`) | ✅ Linux · 🟢 Windows/macOS | Mesmo código; não executada fora do Linux |
| Pontuações HBS-1 | 🟡 | Conjunto de referência ainda não calibrado: valores medidos, pontuações nulas (tarefa 11) |
