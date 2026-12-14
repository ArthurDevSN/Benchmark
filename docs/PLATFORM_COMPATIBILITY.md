# Matriz de compatibilidade por plataforma

Legenda de **status de validação** (honesta — nada é declarado validado sem execução):

| Símbolo | Significado |
|---|---|
| ✅ | Implementado e **executado** neste repositório: Linux x64 (VM KVM sem GPU, sem sensores térmicos) e Windows 11 x64 (notebook com GPU NVIDIA dedicada e Intel integrada; ver [TEST_REPORT.md §8](TEST_REPORT.md#8-execução-no-windows)) |
| 🟢 | Implementado, compila no mesmo TFM, **não executado em hardware real desta plataforma** |
| 🟡 | Implementado parcialmente ou dependente de hardware/driver específico |
| ⛔ | Não suportado pela plataforma (restrição de API, sandbox ou permissão) — o app detecta e explica |
| 🔜 | Planejado, ainda não implementado |

**Android e iOS.** O código dos heads foi compilado contra os assemblies de referência das plataformas (`Mono.Android`
API 36 e `Microsoft.iOS` do SDK iOS 26.2), com o analisador CA1416 na versão mínima de cada head (API 24 e iOS 15.0) e
avisos tratados como erros. A verificação é reproduzível com `scripts/mobile-typecheck.sh` (ver
[TEST_REPORT.md §5](TEST_REPORT.md#5-heads-android-e-ios-verificação-de-tipos)). No Windows, os dois heads também
compilaram com os *workloads*, e o Android gerou um APK de depuração ([TEST_REPORT.md §8.2](TEST_REPORT.md#82-build-e-testes)).
Nenhum IPA foi gerado, e nada foi executado em aparelho ou emulador. Nessas colunas, 🟢 significa "implementado e verificado por compilação".

Arquiteturas-alvo: Windows x64/ARM64 · macOS x64/ARM64 (Apple Silicon) · Linux x64/ARM64 · Android ARM64/x64 · iOS ARM64.

## 1. Benchmarks

| Funcionalidade | Windows | macOS | Linux | Android | iOS | Observações |
|---|---|---|---|---|---|---|
| CPU portável (ST/MT, 12 workloads) | ✅ | 🟢 | ✅ | 🟢 | 🟢 | Código C# idêntico em todas as plataformas |
| CPU SSE/AVX/AVX2/AVX-512 | ✅ SSE/AVX2 (sem AVX-512 no processador de teste: marcado como não suportado) | 🟢 (Intel) | ✅ (AVX-512 no host de teste) | ⛔ (ARM) / 🟢 x64 emulador | ⛔ | Detecção via `System.Runtime.Intrinsics` |
| CPU NEON (AdvSimd) / AES / SHA ARMv8 | 🟢 ARM64 | 🟢 Apple Silicon | 🟢 ARM64 | 🟢 | 🟢 | Não executado (host x64) |
| Afinidade de threads | ✅ `SetThreadAffinityMask` | ⛔ sem API pública de afinidade | ✅ `sched_setaffinity` | 🟡 permitido pelo kernel, sujeito a cpuset | ⛔ | Desligado por padrão |
| Memória: banda/latência/cache/aleatório | ✅ | 🟢 | ✅ | 🟢 | 🟢 | Buffers nativos alinhados |
| Memória: integridade (padrões) | ✅ | 🟢 | ✅ | 🟢 | 🟢 | Apenas memória alocada pelo app |
| Armazenamento: I/O direto | ✅ `FILE_FLAG_NO_BUFFERING` | 🟢 `F_NOCACHE` | ✅ `O_DIRECT` | 🟢 `O_DIRECT` | 🟢 `F_NOCACHE` | Fallback bufferizado + aviso |
| Armazenamento: seq/aleatório/QD/IOPS/latência | ✅ | 🟢 | ✅ | 🟢 | 🟢 | Somente arquivos temporários próprios |
| GPU OpenGL 3.3+ (7 cenas 2D/3D) | ✅ WGL (janela oculta): NVIDIA, GL 4.6 *core* | 🟢 CGL (GL 4.1 *core*) | ✅ EGL — **executado só com llvmpipe (software)**: GL 4.5 *core* | — (usa GLES) | ⛔ Metal 🔜 | Driver de GPU de hardware exercitado só no Windows (WGL, NVIDIA); CGL só compila |
| GPU OpenGL ES 3.0+ | ⛔ (drivers Windows não expõem GLES) | ⛔ | ✅ EGL (llvmpipe, GLES 3.2) | 🟢 EGL (não executado) | ⛔ (GLES depreciado) | Todos os shaders compilados e validados em GLES 3.2 aqui |
| GPU compute (GL 4.3 / GLES 3.1) | ✅ | ⛔ (GL 4.1 sem compute; Metal 🔜) | ✅ (llvmpipe) | 🟢 se GLES 3.1 | ⛔ | N-body validado contra FP64 em CPU; banda validada por padrão |
| GPU tesselação (GL 4.0 / GLES 3.2) | ✅ | 🟢 | ✅ (llvmpipe) | 🟢 se GLES 3.2 | ⛔ | Lotes de ≤16 384 vértices gerados por *draw* (ver ARCHITECTURE §8) |
| GPU transferência host↔GPU | ✅ | 🟢 | ✅ (llvmpipe) | 🟢 | ⛔ | Informativo (sem pontuação) |
| GPU em renderizador por software | detectado (WARP/GDI Generic) 🟢 | detectado (Apple Software Renderer) 🟢 | ✅ detectado (`EGL_MESA_device_software` + "llvmpipe") | detectado (SwiftShader no emulador) 🟢 | — | **Não roda por padrão**; com `--allow-software-renderer` roda, é marcado e nunca pontuado |
| Vulkan | 🔜 | 🔜 (MoltenVK) | 🔜 | 🔜 | ⛔/MoltenVK | Não implementado, nem a detecção |
| Direct3D 11/12 | 🔜 (detecção do Direct3D 12 e do *feature level* ✅) | ⛔ | ⛔ | ⛔ | ⛔ | |
| Metal | ⛔ | 🔜 (detecção 🟢) | ⛔ | ⛔ | 🔜 (detecção 🟢) | |
| Ray tracing por hardware | 🔜 (detecção DXR ✅) | 🔜 (detecção Metal 🟢) | 🔜 | 🔜 | 🔜 | Teste "ray tracing em compute" disponível onde há compute (sem RT cores) |
| Resoluções offscreen 720p–8K | 🔜 | 🔜 | 🔜 | 🔜 (limitado por memória) | ⛔ | Limite por `GL_MAX_RENDERBUFFER_SIZE` e memória |
| Estresse CPU / memória / combinado | ✅ CPU · 🟢 memória/combinado | 🟢 | ✅ (sem sensores: limite de 10 min) | 🟢 (limites móveis) | 🟢 (limites móveis) | O combinado inclui a GPU quando há carga de GPU disponível; senão roda sem ela, com aviso explícito |
| Estresse GPU | ✅ carga em teste automatizado (NVIDIA); comando `stress gpu` não executado | 🟢 | ✅ (llvmpipe, só com `--allow-software-renderer`) | 🟢 | ⛔ | Cena com sombras contínua; quadro de validação comparado bit a bit a cada 240 quadros / 10 s |

## 2. Identificação de hardware

| Dado | Windows | macOS | Linux | Android | iOS |
|---|---|---|---|---|---|
| CPU modelo/fabricante | CPUID + registro ✅ | `sysctl machdep.cpu.brand_string` 🟢 | CPUID + `/proc/cpuinfo` ✅ | `/proc/cpuinfo`, `Build.SOC_*` 🟢 | `hw.machine` 🟢 (sem nome comercial do SoC) |
| Núcleos físicos/lógicos | `GetLogicalProcessorInformationEx` (inclui núcleos P/E) ✅ | `hw.physicalcpu/logicalcpu`, perflevels 🟢 | `/sys/.../topology` ✅ | `/sys/.../topology` 🟢 | `hw.physicalcpu` 🟢 |
| Frequência base/máx/atual | base: `CallNtPowerInformation` ✅; máx./atual não lidas (a efetiva vem do sensor, §3) | Intel: `hw.cpufrequency` 🟢; Apple Silicon ⛔ | cpufreq ✅ (ausente em VMs) | cpufreq 🟡 | ⛔ |
| Cache L1/L2/L3 | `GetLogicalProcessorInformationEx` ✅ | `sysctl hw.*cachesize` 🟢 | `/sys/.../cache` ✅ | `/sys/.../cache` 🟡 | `sysctl hw.perflevel0.*` / `hw.*cachesize` 🟢 |
| Instruções suportadas | runtime + CPUID ✅ | runtime + `hw.optional.*` 🟢 | runtime + flags ✅ | runtime 🟢 | runtime 🟢 |
| GPU modelo/VRAM/driver | DXGI + Direct3D 12 ✅ | Metal (`MTLDevice`) 🟢 | DRM sysfs ✅ (executado; nenhum dispositivo DRM nesta VM) + NVML 🟡; renderer/versão GL do contexto real em `info` ✅ | GL_RENDERER via EGL 🟢 | Metal 🟢 |
| GPU integrada/dedicada | D3D12 UMA / DXGI ✅ | `hasUnifiedMemory` 🟢 | heurística (boot_vga/fabricante) 🟡 | integrada (SoC) 🟢 | integrada 🟢 |
| RAM total/disponível | `GlobalMemoryStatusEx` ✅ | `hw.memsize` + `host_statistics64` 🟢 | `/proc/meminfo` ✅ | `/proc/meminfo`, senão `ActivityManager.MemoryInfo` 🟢 | `NSProcessInfo.physicalMemory`; disponível = limite do app (`os_proc_available_memory`) 🟢 |
| RAM tipo/frequência/módulos | WMI `Win32_PhysicalMemory` ✅ | `system_profiler` 🟡 | ⛔ sem root (DMI) | ⛔ | ⛔ |
| Armazenamento tipo/interface | `IOCTL_STORAGE_QUERY_PROPERTY` ✅ | `diskutil`/`system_profiler` 🟡 | sysfs ✅ (virtio detectado) | sysfs 🟡 | tipo/interface ⛔ (sandbox); capacidade/livre do volume do app 🟢 |
| SMART/temperatura do disco | ⛔ sem admin | `system_profiler` (status SMART) 🟡 | NVMe hwmon 🟡 / SMART ⛔ sem root | ⛔ | ⛔ |
| Placa-mãe/BIOS/UEFI | registro (dados SMBIOS) + `GetFirmwareType` ✅ | modelo `hw.model` 🟢 | `/sys/class/dmi/id` 🟡 (ausente em VMs) | fabricante/modelo do aparelho, `Build.BOARD`, `Build.BOOTLOADER` 🟢 | modelo do aparelho (`hw.machine`) 🟢; firmware ⛔ |
| Tela/taxa de atualização | `EnumDisplaySettings` ✅ | CoreGraphics (`CGDisplay*`) 🟢 | conectores DRM + EDID 🟡 (sem saídas nesta VM) | `DisplayManager` + `Display.Mode` (resolução física, taxa, densidade) 🟢 | `UIScreen` 🔜 |
| Bateria/modo de energia | `GetSystemPowerStatus`, WMI (capacidade, ciclos), plano e modo de energia ✅ | `pmset`/low power 🟢 | `power_supply`, `platform_profile` 🟡 (código executado; ausentes nesta VM) | `BatteryManager` (carga, estado, carregador, temperatura, ciclos na API 34+), economia de bateria e estado térmico (`PowerManager`) 🟢 | `UIDevice` (carga, estado), `lowPowerModeEnabled`, `thermalState` 🟢 |
| Tempo de atividade | `GetTickCount64` ✅ | `kern.boottime` 🟢 | `/proc/uptime` ✅ | `/proc/uptime` 🟢 | `NSProcessInfo.systemUptime` 🟢 |

## 3. Sensores em tempo real

| Sensor | Windows | macOS | Linux | Android | iOS |
|---|---|---|---|---|---|
| Uso CPU total/por núcleo | PDH ✅ | `host_processor_info` 🟢 | `/proc/stat` ✅ | ⛔ (`/proc/stat` bloqueado desde Android 8; só processo próprio) | 🔜 (`host_processor_info`; ainda não implementado) |
| Frequência CPU | PDH (*% Processor Performance* × *Processor Frequency*) ✅ | ⛔ Apple Silicon | cpufreq 🟡 | cpufreq 🟡 | ⛔ |
| Temperatura CPU | ⛔ sem interface documentada em modo usuário (exige driver de kernel) | ⛔ (somente APIs privadas) — usa estado térmico | hwmon/thermal 🟡 (código executado; esta VM não expõe sensores) | zonas térmicas legíveis no sandbox 🟡 (muitos aparelhos bloqueiam) + temperatura da bateria 🟢; `getThermalHeadroom` 🔜 | ⛔ — usa estado térmico |
| Estado térmico do SO | — | `NSProcessInfo.thermalState` 🟢 | — | `PowerManager.currentThermalStatus` 🟢 | `thermalState` 🟢 |
| GPU uso/frequência/temperatura/potência | PDH *GPU Engine* ✅ + NVML ✅ (NVIDIA) | ⛔ | NVML 🟡 / amdgpu sysfs 🟡 | ⛔ | ⛔ |
| RAM / VRAM | `GlobalMemoryStatusEx` ✅ / PDH *GPU Adapter Memory* ✅ | 🟢 / ⛔ | ✅ / NVML·amdgpu 🟡 | 🟢 / ⛔ | 🟢 / ⛔ |
| Atividade de disco | PDH ✅ | ⛔ 🔜 (IOKit) | `/proc/diskstats` ✅ | ⛔ | ⛔ |
| Consumo energético | ⛔ sem driver | ⛔ (powermetrics exige sudo) | RAPL 🟡 (exige root desde 2020) / bateria `power_now` 🟡 | `BATTERY_PROPERTY_CURRENT_NOW` × tensão 🟡 (descartado fora de 0,01–150 W: unidade varia entre fabricantes) | ⛔ |
| FPS / frame time | 🔜 (do próprio benchmark) | 🔜 | 🔜 | 🔜 | — |

## 4. Distribuição

| Formato | Plataforma | Status |
|---|---|---|
| Self-contained single-file (x64/ARM64) | Windows, macOS, Linux | 🔜 ainda não gerado (tarefa 11) |
| `.deb` | Linux | 🔜 |
| AppImage | Linux | 🔜 (requer `appimagetool`) |
| MSI (WiX) / ZIP | Windows | 🔜 (somente em CI Windows) |
| `.app` + DMG | macOS | 🔜 (requer macOS) |
| APK / AAB | Android | 🟡 APK de depuração gerado no Windows (`dotnet build`), não instalado em aparelho; AAB e APK de release ainda não gerados |
| IPA | iOS | 🔜 exige assinatura/provisionamento e macOS + Xcode (head verificado por compilação) |

## 5. Aplicação (independente de plataforma)

| Funcionalidade | Status | Observações |
|---|---|---|
| Orquestração (progresso, ETA, cancelamento, limpeza) | ✅ Linux e Windows | Ctrl+C testado no Linux durante armazenamento e estresse: código 130, arquivos temporários removidos. No Windows, cancelamento coberto pelos testes de integração |
| Histórico SQLite (WAL, migração, filtros, exclusão) | ✅ Linux | `PRAGMA journal_mode` = `wal` verificado |
| Exportação JSON / CSV / HTML / PDF | ✅ Linux | PDF verificado com `qpdf --check` e renderizado; HTML renderizado no Chromium (claro/escuro) |
| Importação com verificação de integridade | ✅ Linux | Arquivo adulterado recusado (código 5); hash preservado no ciclo exportar → importar → exportar |
| Comparação e detecção de regressão | ✅ Linux | Regressão só é sinalizada acima de max(5 %, 3 × CV) |
| CLI (`info`, `run`, `stress`, `compare`, `history`, `import`, `monitor`) | ✅ Linux e Windows · 🟢 macOS | Mesmo código. No Windows, `info`, `run`, `stress` e `monitor` foram executados à mão; `compare` e `history`, pelos testes de integração; `import` não foi executado |
| Pontuações HBS-1 | ✅ CPU, memória, armazenamento · ⛔ GPU | Calibrado em 2026-12-11 (HB-REF-1, 7 execuções no modo Padrão; ver BENCHMARK_METHODOLOGY.md §5). Sem referência de GPU, a pontuação geral é parcial. |
| Testes automatizados | ✅ Linux: 189 aprovados · ✅ Windows: 204, com 196 aprovados e 8 ignorados | Unidade, motor, integração (SQLite, exportação/importação, CLI como processo, execuções reais, cancelamento, concorrência) e UI headless. Os 15 testes a mais foram criados na execução do Windows; lá, os 8 ignorados exigem OpenGL ES ou um renderizador por software. Ver TEST_REPORT.md |
