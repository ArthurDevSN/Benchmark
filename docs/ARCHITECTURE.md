# Arquitetura — HardwareBenchmark

> Documento vivo. Registra a análise técnica feita **antes** da implementação, as decisões
> arquiteturais (com justificativa) e o registro de riscos. O estado de cada funcionalidade
> por plataforma está em [PLATFORM_COMPATIBILITY.md](PLATFORM_COMPATIBILITY.md).

## 1. Princípios

- **Clean Architecture**: dependências apontam para dentro (Domain ← Engine ← Application ← Infra/Platform/UI ← Heads).
- **Motor independente de UI**: `HardwareBenchmark.Engine` e `HardwareBenchmark.Engine.Gpu` não conhecem Avalonia, EF Core nem DI. A mesma engine é usada pela GUI e pela CLI.
- **Nada inventado**: todo dado de hardware/sensor é lido de uma API real; quando não há fonte confiável o valor é `Indisponível` com o motivo. Não há mocks fora dos projetos de teste.
- **Medição antes de estética**: warm-up, iterações, mediana, CV, validação de resultado computacional, registro de condições de execução.
- **Offline-first e privacidade**: SQLite local, sem telemetria, identificadores de máquina apenas como *hash*.
- **Projetos só quando há fronteira real** (dependências nativas, TFM ou ciclo de release distintos).

## 2. Avaliação da estrutura proposta e consolidações

A estrutura inicial sugerida tinha 19 projetos em `src/`. Após a análise, a solução final tem 11:

| Proposto | Final | Justificativa |
|---|---|---|
| `Engine.Cpu`, `Engine.Memory`, `Engine.Storage` | **consolidados em `Engine`** (pastas `Cpu/`, `Memory/`, `Storage/`) | Mesmas dependências (somente BCL), mesmo ciclo de versão (versão da suíte), nenhum consumidor independente. Assemblies separados só adicionariam referências e risco de versões cruzadas. |
| `Engine.Gpu` | **mantido separado** | Tem dependências nativas (Silk.NET, EGL/WGL/CGL, drivers). O motor puro não pode herdá-las; heads sem GPU podem omiti-lo. |
| `Monitoring` | **consolidado em `Application/Monitoring`** | O núcleo do monitoramento (loop de amostragem, buffers circulares, agregação min/max/média, guarda térmica) é lógica de aplicação sobre uma porta (`ISensorSource`). É consumido pelos testes de estresse (Application) e pela UI; um assembly separado criaria ciclo ou forçaria mover as portas. |
| `Platform.Windows`, `Platform.MacOS`, `Platform.Linux` | **consolidados em `Platform`** (pastas `Windows/`, `Linux/`, `Darwin/`) | Todos compilam para `net10.0` com guardas de runtime (`[SupportedOSPlatform]` + analisador CA1416 garantem segurança em compilação). Sempre são distribuídos juntos em builds desktop/CLI. Android reutiliza os leitores Linux (`/proc`, `/sys`) e iOS reutiliza os leitores Darwin (`sysctl`, Mach) — projetos separados forçariam referências cruzadas. |
| `Platform.Android`, `Platform.iOS` | **incorporados aos heads `Android` e `iOS`** | Exigem TFMs `net10.0-android`/`net10.0-ios` e workloads; somente o respectivo head os consome. |
| `UI`, `Desktop`, `Android`, `iOS`, `CLI`, `Domain`, `Application`, `Infrastructure` | mantidos | Fronteiras reais de camada/TFM. |

## 3. Grafo de dependências

```mermaid
graph TD
  Domain[HardwareBenchmark.Domain]
  Engine[HardwareBenchmark.Engine<br/>CPU · Memória · Armazenamento]
  Gpu[HardwareBenchmark.Engine.Gpu<br/>OpenGL/GLES · contextos EGL/WGL/CGL]
  App[HardwareBenchmark.Application<br/>orquestração · monitoramento · estresse · comparação]
  Infra[HardwareBenchmark.Infrastructure<br/>EF Core/SQLite · export/import · Serilog]
  Plat[HardwareBenchmark.Platform<br/>Windows · Linux · Darwin]
  UI[HardwareBenchmark.UI<br/>Avalonia MVVM]
  Desk[HardwareBenchmark.Desktop]
  And[HardwareBenchmark.Android]
  Ios[HardwareBenchmark.iOS]
  Cli[HardwareBenchmark.CLI]

  Engine --> Domain
  Gpu --> Engine
  App --> Engine
  Infra --> App
  Plat --> App
  UI --> App
  Desk --> UI & Infra & Plat & Gpu
  And --> UI & Infra & Plat & Gpu
  Ios --> UI & Infra & Plat
  Cli --> Infra & Plat & Gpu
```

## 4. Responsabilidades

| Projeto | Responsabilidade | Dependências externas |
|---|---|---|
| Domain | Modelos de resultado, snapshot de hardware, estatística (mediana, desvio, CV, IC 95%, MAD), regras de comparabilidade, **modelo de pontuação versionado** | nenhuma |
| Engine | Runtime de medição (warm-up, calibração, iterações, *blackhole*, validação, condições de GC/JIT), workloads de CPU, memória e armazenamento | BCL + `System.Runtime.Intrinsics` |
| Engine.Gpu | Abstração gráfica, backend OpenGL 3.3+/GLES 3.0+, contextos offscreen por SO, cenas, compute, métricas de quadro | Silk.NET.OpenGL (somente bindings) |
| Application | Portas (repositório, plataforma, sensores, exportadores), orquestrador de suítes (progresso, ETA, cancelamento), monitoramento, política de segurança e execução de estresse, comparação e detecção de regressão | Microsoft.Extensions.* abstrações |
| Infrastructure | EF Core 10 + SQLite (WAL, migrations), configurações JSON, Serilog, exportadores JSON/CSV/HTML/PDF, importador com verificação de integridade | EF Core, Serilog |
| Platform | Identificação de hardware, sensores e capacidades por SO | System.Management (WMI), Silk.NET.DXGI/Direct3D12 (somente Windows em runtime) |
| UI | Views/ViewModels das 12 telas, controles de gráfico próprios, temas, localização pt-BR/en | Avalonia 12, CommunityToolkit.Mvvm |
| Heads | Composition root (DI), ciclo de vida, integrações específicas (Android/iOS) | Avalonia.Desktop/Android/iOS, System.CommandLine |

## 5. Fluxo de uma execução

```mermaid
sequenceDiagram
  participant UI as UI/CLI
  participant O as BenchmarkOrchestrator
  participant M as MonitoringService/TelemetryRecorder
  participant P as ITestPlanSource (por categoria)
  participant T as IBenchmarkTest
  participant S as ScoringModel
  participant DB as IRunRepository (SQLite)
  UI->>O: RunAsync(BenchmarkRequest, IProgress, CancellationToken)
  O->>O: captura de hardware (IHardwareInfoProvider) e ambiente (ISA, memória, caches)
  O->>M: lease de sensores (conjunto reduzido) + carga de fundo
  O->>P: CreatePlan(perfil do modo, ambiente, opções) → TestPlan (testes + recursos)
  loop cada teste suportado (os não suportados viram resultado "Unsupported" com motivo)
    O->>T: RunAsync(contexto: perfil, threads, progresso, cancelamento)
    T->>T: preparação fora do tempo medido, warm-up, calibração, N iterações (Stopwatch)
    T->>T: validação (checksum / referência independente)
    T-->>O: TestResult (amostras, estatística, validação, avisos)
  end
  O->>P: Dispose do plano (o armazenamento apaga seus arquivos aqui, também em cancelamento/erro)
  O->>S: pontuações (HBS-1, referências embutidas; nulas para testes sem referência, como os de GPU)
  O->>O: privacidade (remove caminhos do usuário) + hash de integridade
  O-->>UI: BenchmarkRun
  UI->>DB: SaveAsync (a UI/CLI decide: execuções canceladas ou --no-save não são gravadas)
```

O mesmo desenho vale para o estresse (`StressTestService`): a política de segurança (`StressSafetyPolicy`) avalia o
pedido antes de iniciar; as cargas vêm de `IStressWorkloadSource` (CPU, memória e, com o motor gráfico, GPU); o
`StressMonitor` verifica limites a cada quadro de monitoramento e produz veredito, evidências e curvas de vazão.

## 6. Modelo de threads

- A UI nunca executa carga: o orquestrador e o serviço de estresse rodam fora da thread do chamador (`Task.Run`); workloads multi-thread criam threads próprias (`hb-worker-*`, `hb-stress-*`; não usam o ThreadPool, para evitar *ramp-up* do pool) sincronizadas por barreira. O tempo de cada execução é marcado pelos próprios *workers* (do primeiro início ao último fim), nunca pela thread que coordena, que pode ser suspensa pelo sistema.
- `ExecutionGate` garante uma única medição por vez (benchmark **ou** estresse): uma segunda chamada falha imediatamente em vez de disputar a CPU.
- Monitoramento: uma thread `hb-monitoring` (prioridade AboveNormal, para que as verificações de segurança do estresse não atrasem sob carga total) amostra a união dos sensores pedidos pelos *leases* ativos, no menor intervalo pedido; sem *leases* ela dorme.
- O progresso chega à UI via `IProgress<T>` com *throttling* (100 ms por teste); a CLI usa um `IProgress` síncrono para não reordenar mensagens.
- Cancelamento cooperativo: cada kernel verifica o `CancellationToken` em granularidade ≤ ~50 ms; Ctrl+C/SIGTERM na CLI cancela o token e o processo aguarda até 30 s pela limpeza.
- O contexto gráfico vive em uma thread de renderização dedicada (contextos GL são *thread-affine*).

## 7. Abstração de plataforma e capacidades

Portas em `Application.Abstractions`:

- `IHardwareInfoProvider` → `HardwareSnapshot` (CPU, GPU, memória, armazenamento, sistema, tela, bateria, energia), leituras baratas (memória, energia/estado térmico, bateria, caches) e `ResolveStorageDevice(caminho)` (dispositivo físico que guarda os arquivos de teste).
- `ISensorSource` → descobre e amostra sensores (uso de CPU total/núcleos, frequência, temperatura, potência, *throttling*, GPU, RAM, disco, bateria); `Diagnostics` explica sensores ausentes.
- `IRunRepository`, `IReportExporter`, `ISettingsStore` → histórico, exportação e configurações (implementados em Infrastructure).

Portas em `Engine.Abstractions` (implementadas pelos motores, consumidas pela Application):

- `ITestPlanSource` → plano de testes de uma categoria para um modo (`TestPlan` é `IDisposable`: recursos como a sessão de armazenamento são liberados — e seus arquivos apagados — no `Dispose`).
- `IStressWorkloadSource` → disponibilidade (a partir do ambiente **e das opções da carga**: API gráfica, resolução, permissão para renderizador por software) e criação das cargas de estresse (CPU, memória; GPU pelo motor gráfico, registrado com `AddGpuEngine()`).

Capacidades não são um serviço à parte: cada teste responde `CheckAvailability(ambiente)` com o **motivo** quando não pode rodar (ISA, memória, espaço livre, API gráfica), cada carga de estresse idem, e as fontes de sensores/hardware publicam diagnósticos. A UI e a CLI exibem esses motivos.

Implementações: `LinuxHardwareInfoProvider`, `WindowsHardwareInfoProvider`, `DarwinHardwareInfoProvider` (macOS) no projeto Platform; provedores Android/iOS nos heads móveis, que decoram/estendem os leitores Linux/Darwin.

## 8. Motor gráfico (Engine.Gpu)

- **APIs implementadas**: OpenGL 3.3+ *core* e OpenGL ES 3.0+ (`GpuApi`). Recursos por versão: tesselação (GL 4.0 / GLES 3.2) e *compute* (GL 4.3 / GLES 3.1); cada teste declara o que precisa e é marcado como não suportado, com motivo, quando o driver não oferece. Vulkan, Direct3D 11/12 e Metal **não estão implementados** (ROADMAP); no iOS a categoria GPU aparece indisponível com motivo.
- **Contextos offscreen próprios**, sem GLFW e sem janela visível: **EGL** (Linux/Android) com enumeração de dispositivos (`EGL_EXT_device_enumeration`/`platform_device`: dispositivos de hardware primeiro, depois de software, plataforma *surfaceless* e display padrão), **WGL** com janela oculta (Windows) e **CGL** (macOS, `kCGLPFAAccelerated`, perfil 4.1/3.2 *core*). Cada tentativa que falha é registrada (diagnóstico). Uma API escolhida explicitamente nunca é trocada por outra, para não rotular errado o resultado.
- **Uma thread por teste**: o contexto OpenGL pertence a uma thread, então cada teste cria e destrói o seu numa thread dedicada (`GpuThread`). O *probe* do driver (`GpuProbe`) roda em thread própria com tempo limite de 20 s e fica em cache por API; o display EGL nunca é finalizado (pode ser compartilhado com o toolkit da UI).
- **Sem VSync**: tudo é renderizado em um FBO do próprio app (RGBA8 + profundidade 24 bits) que nunca é apresentado — sem `SwapBuffers`, sem compositor, sem limite de taxa de atualização.
- **Ritmo de quadros**: cada quadro termina com uma *fence*; no máximo 2 quadros em voo (a CPU grava o quadro n+1 enquanto a GPU executa o n). Tempo de quadro = intervalo entre conclusões de *fences* consecutivas, que é a taxa da GPU quando ela é o gargalo. A espera é feita em fatias de 50 ms (cancelamento responsivo) e um quadro que não termina em 120 s é tratado como travamento do driver. Não são usadas *timer queries* (`GL_TIME_ELAPSED`): não existem em OpenGL ES sem extensão e mediriam só o tempo de GPU, não a taxa entregue.
- **Conteúdo determinístico**: a animação avança 1/60 s por quadro (índice do quadro, nunca relógio), então qualquer quadro pode ser reproduzido exatamente.
- **Métricas**: FPS por iteração (os quadros medidos são divididos em K grupos de mesmo tamanho, K = iterações do modo), FPS médio, 1% low e 0,1% low (taxa equivalente à média dos 1% / 0,1% quadros mais lentos, só com ≥100 / ≥1000 quadros), percentis de tempo de quadro P50/P90/P95/P99/P99.9 (interpolação linear) e quadro mais lento, além da série de tempos de quadro (≤500 pontos, mantendo o pior quadro de cada balde). Aquecimento e medição seguem `GpuWarmUp`/`GpuTestDuration` do modo (Quick 1 s/4 s, Standard 2 s/12 s, Extended 3 s/45 s), com pelo menos 3 quadros por iteração e limite rígido de 3× a duração + 10 s.
- **Validação**: o quadro 90 é renderizado e lido antes e depois da medição — os *hashes* têm de ser idênticos e a cobertura mínima atingida; o ray tracing ainda é comparado, em 384 pixels amostrados, com a mesma implementação em CPU (±4/255); o N-body é comparado com um cálculo FP64 em CPU; a banda é verificada por janelas com padrão conhecido; a transferência é relida e comparada. Falha de validação torna o resultado não pontuável.
- **Renderizador por software ou virtual**: software (llvmpipe, softpipe, swrast, lavapipe, SwiftShader, Microsoft Basic Render/WARP, GDI Generic, Apple Software Renderer, OSMesa) é detectado pela plataforma (`EGL_MESA_device_software`, formato de pixel genérico no WGL) ou pela string do renderer; virtual (virgl, SVGA3D/VMware, VirtualBox, Parallels) pela string. **Por padrão os testes de GPU não rodam em renderizador por software** (motivo explícito); com `--allow-software-renderer` (ou a configuração `GpuAllowSoftwareRenderer`) rodam, recebem aviso e **nunca são pontuados**. A classe do renderizador (`hardware`/`software`/`virtual`) entra nos parâmetros do resultado, que fazem parte da chave de comparabilidade: classes diferentes nunca são comparadas. API, versão, renderer, fornecedor e caminho do contexto ficam em `Info`.
- **Pontuação das cenas** definida apenas para o preset High em 1080p; outros presets e resoluções são medidos e comparáveis entre si, mas informativos (preset e resolução também são parâmetros).

| Teste | Carga | Unidade | Grupo |
|---|---|---|---|
| `gpu.scene.sprites` | Milhares de sprites girando, coloridos, com *alpha blending* e atlas com mipmaps (amostragem, *blending*, *fill rate*) | FPS | GPU |
| `gpu.scene.lighting` | Grade de esferas e toros instanciados, Blinn-Phong por pixel com sol e até 32 luzes pontuais, neblina | FPS | GPU |
| `gpu.scene.shadows` | Cena anterior + passe de *shadow map* direcional com PCF | FPS | GPU |
| `gpu.scene.reflections` | Cena anterior + reflexo planar (cena espelhada em textura, chão com ondulação e Fresnel) | FPS | GPU |
| `gpu.scene.particles` | Centenas de milhares de partículas animadas no *vertex shader*, *blending* aditivo | FPS | GPU |
| `gpu.scene.raytracing` | Ray tracing de esferas em *fragment shader* (sombras, reflexos) — sombreamento programável, **não** RT por hardware | FPS | GPU |
| `gpu.scene.tessellation` | Terreno em *patches* subdivididos pela tesselação e deslocados por ruído fractal | FPS | GPU |
| `gpu.compute.nbody` | N-body de 16 384 corpos, FP32, *tiles* em memória compartilhada | Ginteractions/s | GPU Compute |
| `gpu.compute.bandwidth` | Cópia buffer→buffer de 256 MiB (64 MiB em móveis) por *compute shader* | GB/s | GPU Compute |
| `gpu.transfer` | Envio de 64 MiB pelo driver; leitura de volta como métrica secundária | GB/s | informativo |

Particularidade registrada: o terreno é desenhado em lotes de no máximo 16 384 vértices gerados por chamada (o mesmo em todo renderizador). Um único *draw* gigante é válido, mas o Mesa llvmpipe fica quadraticamente mais lento e corrompe a geometria acima de ~64 mil vértices gerados (observado nesta VM: 45 s por quadro e 5% de cobertura no preset High antes do ajuste; 0,6 s e 61% depois).

O estresse de GPU (`GpuStressWorkload`) renderiza continuamente a cena com sombras e, a cada 240 quadros (e no mínimo a cada 10 s), renderiza de novo o quadro 90 e o compara bit a bit com a referência capturada no início: cada diferença conta como erro.

## 9. Persistência

- EF Core 10 + SQLite, `IDbContextFactory` (contextos curtos, seguros entre threads), modo WAL ativado após a migração (GUI e CLI podem compartilhar o banco), migrations em `Infrastructure/Persistence/Migrations` (ferramenta local `dotnet-ef` fixada em `dotnet-tools.json`).
- Tabelas: `Devices` (impressão digital, nome editável), `Runs` (colunas de resumo para listagem/filtros — data, modo, status, pontuações, CPU/GPU, veredito de estresse — **mais o documento completo da execução em JSON**, que é a fonte de verdade) e `TestResults` (uma linha por teste: chave de comparabilidade, valor, unidade, pontuação; alimenta tendências e detecção de regressão sem desserializar execuções).
- `DateTimeOffset` gravado como binário ordenável (o provedor SQLite não ordena `DateTimeOffset` nativamente).
- Exclusão em cascata; dispositivos sem execuções são removidos; `DeleteAll` termina com `VACUUM`.
- Local: `LocalApplicationData/HardwareBenchmark/` (banco `history.db`, `settings.json`, `logs/`), ou a pasta da variável `HARDWAREBENCHMARK_DATA_DIR` / opção `--data-dir` da CLI.

## 10. Exportação, importação e integridade

- Documento canônico `hb-report` versão 1 (JSON, `ReportSerializer` com *source generation*) com hash por execução: `sha256:` + SHA-256 do JSON canônico (chaves ordenadas, compacto). Ficam fora do hash os campos que mudam legitimamente depois da gravação: o próprio hash, `isImported`, `importSource`, `notes`, `device.name` e `hardware.system.hostName` — renomear o dispositivo, anotar, importar ou ocultar o nome do computador não invalida o resultado. O hash detecta corrupção/edição; **não** é assinatura criptográfica (não há chave secreta) — limitação documentada.
- Importação: arquivo com hash divergente é recusado (código de saída 5 na CLI) a menos que o usuário aceite explicitamente; nesse caso continua marcado como modificado. Execuções importadas recebem `isImported` e o nome do arquivo de origem; ids repetidos são ignorados (ou substituídos com `--force`).
- Privacidade: ao final de cada execução, a pasta pessoal e o nome do usuário são removidos de todos os textos (caminhos viram `~`); o nome do computador fica só no histórico local e sai das exportações, salvo opção explícita; o dispositivo é identificado por um *hash* de campos estáveis de hardware (nunca números de série).
- `ReportBuilder` monta um documento neutro (títulos, tabelas, pares chave/valor, gráficos de barras e de linha) a partir das execuções — com seção de comparação quando há duas ou mais — e dois renderizadores o desenham: HTML autocontido (CSS claro/escuro, SVG embutido, sem scripts) e PDF gerado por escritor próprio (PDF 1.4, Helvetica/WinAnsi com métricas AFM, *streams* comprimidos, cabeçalhos de tabela repetidos entre páginas; caracteres fora do WinAnsi têm substitutos — `≈`→`~`, `→`→`->`, espaços Unicode→espaço). CSV: RFC 4180, UTF-8 com BOM, cultura invariante, uma tabela com coluna `record_type` (score/test/metric/stress) e proteção contra injeção de fórmulas.
- Detalhes por teste: após a tabela de cada categoria, os relatórios HTML/PDF listam as métricas secundárias dos testes concluídos (FPS 1% e 0,1% low, percentis de tempo de quadro, IOPS e latências de armazenamento, eficiência por threads, níveis de cache) e desenham cada série do teste (tempos de quadro, varreduras de latência/largura de banda, vazão por tamanho de bloco, aceleração por threads); o eixo X é logarítmico quando todos os X são positivos e max/min ≥ 64 (varreduras de KiB a GiB). O CSV traz uma linha `metric` por métrica secundária (chave `<teste>/<métrica>`, com a versão, a categoria e os parâmetros do teste) e a saída de texto da CLI uma tabela "Additional metrics" por categoria. Os nomes de métricas, séries e eixos são traduzidos pelas chaves `metric.*`, `series.*` e `axis.*` (com padrões `metric.<prefixo>.*` para chaves variáveis como `efficiency.8` e `block.4k`); sem tradução, vale o nome em inglês gravado pelo motor.
- Textos de relatório e UI ficam na Application (`Localization/Strings.en.json` e `Strings.pt-BR.json`, recursos embutidos com `WithCulture="false"` — sem isso o MSBuild os moveria para assemblies satélite). Mensagens geradas pelo motor (avisos, motivos) são gravadas em inglês no resultado; a tradução de nomes de testes (`test.<id>`) entra com a UI.

## 10.1 Linha de comando

`hardwarebenchmark` (projeto CLI) usa os mesmos serviços da GUI (`CliHost` monta o mesmo contêiner de DI):
`info [--json] [--sensors]` (inclui o contexto gráfico real aberto pelo *probe*), `run <cpu|gpu|memory|storage|all>… [--preset] [--output] [--json] [--list] …`,
`stress <cpu|gpu|memory|combined> --duration …` (ambos com `--gpu-preset`, `--resolution`, `--gpu-api auto|opengl|opengles` e `--allow-software-renderer`), `compare <arquivos ou ids>…`, `history list|show|export|delete|devices`,
`import <arquivos>…` e `monitor`. Resultados vão para stdout e progresso/avisos para stderr (redirecionáveis em CI);
números usam cultura invariante. Códigos de saída: 0 sucesso, 1 erro, 2 uso inválido, 3 execução parcial ou parada
por segurança, 4 erros detectados no estresse, 5 falha de integridade, 130 cancelado (Ctrl+C).

## 11. Decisões técnicas (ADR resumido)

| # | Decisão | Motivo |
|---|---|---|
| 1 | **.NET 10 LTS** (SDK 10.0.1xx) mesmo com .NET 11 disponível | Requisito; suporte longo. Pacotes Microsoft.* fixados na linha 10.0.x. |
| 2 | **Avalonia 12.2.1** + Fluent2 | Versão estável atual; heads móveis exigem `net10.0-android36.0`/`net10.0-ios26.0`. |
| 3 | **xUnit v3** (3.2.x) | Exigido pelo `Avalonia.Headless.XUnit` 12 (`xunit.v3.extensibility.core` 3.2.2). |
| 4 | **Silk.NET 2.23** apenas para bindings GL | Bindings tipados e testados; criação de contexto própria (ver §8). |
| 5 | Gráficos próprios (DrawingContext) | Baixo overhead no monitoramento, sem dependências pré-release, controle total. |
| 6 | Escritor de PDF próprio | Evita licenças comerciais (QuestPDF) e dependências de fontes nativas. |
| 7 | Sem LibreHardwareMonitor | Requer driver de kernel/administrador (o driver WinRing0 é sinalizado por antivírus). Requisito: sem privilégios. |
| 8 | System.CommandLine 2.0.x | Versão estável alinhada ao .NET 10. |
| 9 | Pontuação só com workloads **portáveis** | Mesma carga em todas as arquiteturas; caminhos ISA-específicos (AVX2, AVX-512, NEON, AES-NI…) são medidos e exibidos à parte. Ver BENCHMARK_METHODOLOGY.md. |
| 10 | Memória nativa (`NativeMemory.AlignedAlloc`) nos testes de banda/latência | Separa banda física de efeitos do GC; teste de alocação gerenciada é explicitamente rotulado. |
| 11 | Execução gravada inteira como JSON + colunas de resumo | O documento da execução evolui (novas métricas, séries) sem migração a cada mudança; colunas e `TestResults` cobrem listagem, filtros e tendências. O mesmo JSON é o formato de exportação, então histórico e arquivos têm a mesma fidelidade. |
| 12 | Fontes de testes e de cargas de estresse definidas no Engine (`ITestPlanSource`, `IStressWorkloadSource`) | O motor gráfico se registra sem que o orquestrador o conheça; *heads* sem GPU simplesmente não o registram e a categoria aparece como indisponível. |
| 13 | Profundidade de fila do armazenamento emulada por threads (N threads com E/S síncrona = QD N) | Portável em todos os SOs sem io_uring/IOCP/kqueue; rotulado "QD N" (não "QnT1") porque difere de ferramentas que mantêm N requisições assíncronas a partir de uma thread. |
| 14 | Localização na Application, não só na UI | Relatórios HTML/PDF são gerados também pela CLI; UI e relatórios compartilham as mesmas chaves. |

## 12. Registro de riscos

| Risco | Impacto | Mitigação |
|---|---|---|
| Ambiente de desenvolvimento sem GPU, Windows, macOS, Android ou iOS | Código específico não validado em hardware real | Mesa llvmpipe/lavapipe valida o caminho GL/GLES; Windows/macOS compilam no mesmo TFM; CI com runners Windows/macOS; status "não validado" explícito na matriz. |
| SDK do Ubuntu (source-built) e hosts da Microsoft bloqueados | Workloads Android/iOS não instaláveis aqui | Heads móveis escritos a partir do template oficial do Avalonia 12; build somente em CI (documentado). |
| JIT/Tiered PGO alteram resultados | Variância entre execuções | `AggressiveOptimization` nos kernels, warm-up, mediana, CV, registro do modo de runtime. |
| Eliminação de código morto | Resultados irreais | Todo kernel retorna *checksum* consumido e validado. |
| Cache do SO nos testes de disco | Leituras irreais | I/O direto (`O_DIRECT`, `F_NOCACHE`, `FILE_FLAG_NO_BUFFERING`); fallback marcado; teste "cache do SO" separado para evidenciar a influência. |
| Estresse sem sensores térmicos | Risco ao hardware móvel | Política de segurança limita duração/intensidade quando não há sensores confiáveis; aborta em estado térmico crítico. |
| Alocação excessiva de memória | Encerramento pelo SO (OOM killer, jetsam) | Tamanho derivado da memória disponível com tetos por plataforma; captura de falhas com redução progressiva. |
| Renderizador por software confundido com GPU | Pontuações enganosas | Detecção por strings de renderer/tipo de dispositivo; resultado marcado e excluído de comparações com hardware. |
| APIs privadas para sensores (macOS/iOS) | Rejeição em loja/instabilidade | Não utilizadas; temperaturas indisponíveis nessas plataformas, usa-se o estado térmico público. |
