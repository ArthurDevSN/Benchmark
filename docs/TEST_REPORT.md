# Relatório de testes

Atualizado em 2026-12-11. As §1 a §7 descrevem a etapa no Linux, e a §8, a execução no Windows. Tudo o que está
marcado como executado foi executado no ambiente da seção correspondente. O que não foi executado aparece como tal.

## 1. Ambiente

| Item | Valor |
|---|---|
| Máquina | VM em nuvem (KVM), Intel Xeon @ 2,30 GHz, 4 vCPU com AVX-512, 15,7 GiB, disco virtio-blk ext4 |
| GPU | Nenhuma de hardware; somente Mesa llvmpipe (renderizador por software) |
| Sensores | Nenhum sensor térmico, de frequência ou de energia exposto pela VM |
| Sistema | Ubuntu 24.04.5 LTS, Linux 6.18.44 |
| .NET | SDK 10.0.115, runtime 10.0.15 |

## 2. Build

```bash
dotnet build HardwareBenchmark.Desktop.slnf -c Release -p:ContinuousIntegrationBuild=true
```

| Resultado | Detalhe |
|---|---|
| ✅ 0 avisos, 0 erros | Com `ContinuousIntegrationBuild=true`, todo aviso é tratado como erro (`TreatWarningsAsErrors`). |

Projetos compilados: Domain, Engine, Engine.Gpu, Application, Infrastructure, Platform, UI, Desktop, CLI e os três
projetos de teste.

**Android e iOS não fazem parte deste build:**

- O *workload* Android precisa do Android SDK, cujo servidor de download não está acessível neste ambiente.
- O iOS exige macOS e Xcode.

O código C# dos dois heads foi verificado por compilação contra os assemblies de referência das plataformas
(`scripts/mobile-typecheck.sh`). Os detalhes estão na §5.

## 3. Testes automatizados

```bash
dotnet test HardwareBenchmark.Desktop.slnf -c Release
```

| Projeto | Testes | Resultado | Duração |
|---|---:|---|---:|
| HardwareBenchmark.UnitTests | 82 | ✅ 82 aprovados | 8 s |
| HardwareBenchmark.EngineTests | 70 | ✅ 70 aprovados | 18 s |
| HardwareBenchmark.IntegrationTests | 37 | ✅ 37 aprovados | 11 s |
| **Total** | **189** | ✅ **189 aprovados, 0 falhas, 0 ignorados** | |

A tabela mostra a execução final desta etapa (2026-12-11, 20:10 UTC), com os três projetos em paralelo. O histórico
das execuções da suíte nesta etapa foi este:

- **Antes da correção da §6** (186 testes), a suíte passou em várias execuções, entre elas 8 seguidas em loop, mas
  falhou uma vez. O teste `CliTests.Run_OfOneQuickTest_StoresNothingWithNoSave_AndPrintsASealedResult` excedeu o
  prazo de 3 min, e a investigação dessa falha revelou o defeito da §6.
- **Depois da correção** (189 testes, com os 3 de `Runtime.WorkerGroupTests`), todas as execuções passaram: 8 seguidas
  em loop, com o estresse da CLI rodando ao mesmo tempo como carga, e as execuções avulsas, incluindo a final.

### 3.1 O que cada grupo cobre

| Classe | Testes | Tipo | Cobertura |
|---|---:|---|---|
| `Scoring.ScoringModelTests` | 17 | unidade / pontuação | Fórmula por teste, sentido menor-é-melhor, resultados não pontuáveis, unidade/versão divergentes, média geométrica, CPU composta, grupos parciais, pesos renormalizados, GPU compute fora da geral, determinismo e independência de ordem, chaves de comparabilidade |
| `Scoring.ReferenceSetTests` | 6 | regressão / pontuação | Calibração embutida: versão do modelo e da suíte, sistema de referência documentado, valores finitos e positivos com ≥ 3 execuções, correspondência 1:1 com os testes pontuados do catálogo (mesma unidade), *round trip* JSON |
| `Statistics.SampleStatisticsTests` | 18 | unidade | Mediana, desvio, CV e IC95 conferidos à mão, t de Student, percentis, outliers (z-score modificado, piso de 1 %), entradas vazias/NaN/infinitas rejeitadas |
| `Comparison.ComparisonTests` | 10 | unidade | Diferenças relativas, recusa de versões e modos incompatíveis, detecção de regressão e melhoria, ruído ignorado, base só com execuções anteriores do mesmo dispositivo |
| `Stress.StressServiceTests` | 6 | concorrência / cancelamento / segurança | Serviço de stress real com carga e sensores simulados *(dublês somente de teste)*: parada automática no limite de temperatura, parada imediata pelo usuário (< 5 s), perda de foco = interrupção por segurança, erros = veredito, pontos de vazão ≥ 0,5 s sem queda falsa, recusa de duração curta e de teste longo não confirmado |
| `Stress.StressNoticeTests` | 8 | unidade | Avisos e recusas da política de segurança registrados em inglês e traduzidos (duração mínima/máxima, estado térmico, bateria) |
| `Export.ReportDetailsTests` | 6 | exportação | Nomes de métricas, séries, CSV de métricas secundárias, eixo log no HTML, texto PDF |
| `SensorNameTests` | 11 | unidade | Tradução dos nomes de sensores conhecidos, mantendo os nomes de plataforma |
| `Benchmarking.RunConditionsTests` | 6 | regressão / unidade | Aviso de máquina virtual: vale o veredito do provedor, e o hipervisor só decide quando o provedor não sabe (a partição raiz do Hyper-V não é VM) |
| `Benchmarking.OrchestratorOrderTests` | 2 | regressão / orquestração | Resultados na ordem do plano, com os testes não suportados e os cancelados no lugar deles |
| `Platform.ProcessorTimeTests` | 7 | regressão / unidade | Uso da CPU no Windows calculado dos valores brutos do PDH: fórmula do contador, valores que o PDH rejeita (medidos num processador híbrido) limitados a 0–100 %, intervalo em que o relógio não avançou |
| `Runtime.WorkerGroupTests` | 3 | regressão / concorrência | Intervalo medido nunca menor que o trabalho, mesmo com a CPU sobrecarregada e a thread que coordena suspensa (defeito da §6); intervalo do primeiro início ao último fim entre vários *workers*; erro de um *worker* repassado sem inutilizar o grupo |
| `Cpu.CapabilityTests` | 4 | capacidade | Flags de ISA = `System.Runtime.Intrinsics`; cada teste de CPU é suportado ou explica por quê, nos 3 modos |
| `Storage.StorageSafetyTests` | 4 | segurança / cancelamento | Disco real: nenhum arquivo deixado ao terminar ou ao cancelar; arquivo pessoal intacto (hash e data); arquivos alheios nunca apagados (só sobras antigas com o prefixo do app); orçamento de escrita respeitado; tamanho mínimo e reserva de espaço |
| `Gpu.GpuLogicTests` | 37 | unidade | Lógica do motor gráfico independente de driver |
| `Gpu.GpuLiveTests` | 22 | integração | Contextos EGL reais (llvmpipe): cada cena renderiza o mesmo quadro duas vezes e cobre a imagem (GL e GLES), compute confere o 1º passo com a referência, métricas de quadro, cancelamento rápido, renderizador por software recusado salvo permissão explícita, carga de stress com verificação de quadros |
| `Persistence.RunRepositoryTests` | 8 | persistência / concorrência | SQLite real: *round trip* idêntico com hash válido, filtros e ordenação, metadados locais sem quebrar o hash, substituição, exclusão (com dispositivos órfãos), histórico por teste, **24 gravações concorrentes** em 6 threads, duas instâncias no mesmo banco (WAL) |
| `Reports.ExportImportTests` | 14 | exportação / importação | JSON → importação em outro histórico (marcado como importado, hash válido), **adulteração detectada e recusada** (aceita só com permissão explícita, e continua marcada), duplicatas, nome do computador removido das exportações, arquivos inválidos/versões futuras rejeitados, CSV, HTML autocontido com texto do usuário escapado, PDF estruturalmente válido (tabela xref conferida objeto a objeto) |
| `Benchmarking.OrchestratorTests` | 3 | integração / cancelamento | Execução real (provedor Linux, motor, pontuação calibrada): valores validados, pontuação parcial correta, hash; cancelamento após o 1º teste mantém o concluído e marca o resto; armazenamento cancelado não deixa arquivo |
| `Cli.CliTests` | 9 | integração (processo) | `hardwarebenchmark` como processo separado: `compare` (JSON, +20 % conferido), recusa de arquivo modificado (código 5) e `--allow-modified`, `info --json` sem nome do computador, `run` real com `--no-save` (nada no histórico), códigos de saída de uso inválido (2) e stress curto recusado (1). Se a ferramenta não terminar em 3 min, a falha mostra a saída e o fim do log dela |
| `Ui.ScreenTests` | 3 | UI headless | Aplicação real com renderização Skia (Avalonia Headless): as 12 telas abrem, encontram sua *view* e renderizam; layout compacto em janela estreita; idioma (pt-BR/en) e tema (escuro/claro) aplicados na hora |

As classes `Benchmarking.RunConditionsTests`, `Benchmarking.OrchestratorOrderTests` e `Platform.ProcessorTimeTests`
foram criadas na execução do Windows (§8.4) e não entram na contagem da §3.

Os dublês de teste (Moq e classes *fake*) existem somente nos projetos de teste. O código de produção não contém
dados simulados.

## 4. Calibração do HBS-1

O procedimento e os valores estão em [BENCHMARK_METHODOLOGY.md §5](BENCHMARK_METHODOLOGY.md#5-calibração-hb-ref-1).
Foram 7 execuções no modo Padrão, todas concluídas, com 36 testes pontuáveis validados.

### 4.1 Verificação na máquina de referência

Depois da calibração, 4 execuções no modo Padrão, que não entraram no cálculo das referências, foram pontuadas pelo
aplicativo com as referências embutidas. Elas rodaram em 2026-12-11, das 19:47 às 20:05 UTC, com a VM ociosa (carga
de fundo de 0,2 a 1 %):

```bash
hardwarebenchmark run cpu memory storage --preset standard --no-save --json
```

| Pontuação | 1ª | 2ª | 3ª | 4ª | Mediana |
|---|---:|---:|---:|---:|---:|
| CPU 1 thread | 919,3 | 955,7 | 966,9 | 910,2 | 937,5 |
| CPU multi-thread | 826,0 | 881,9 | 818,4 | 811,5 | 822,2 |
| CPU | 871,4 | 918,1 | 889,6 | 859,4 | 880,5 |
| Memória | 897,7 | 992,5 | 887,8 | 947,9 | 922,8 |
| Armazenamento | 901,0 | 886,0 | 839,4 | 1041,9 | 893,5 |
| **Geral** (parcial, sem GPU) | **879,3** | **923,4** | **874,1** | **907,4** | **893,3** |

As 4 execuções terminaram com status *Completed*: os 49 testes foram concluídos, e os 36 pontuáveis passaram na
validação.

**As pontuações ficaram abaixo de 1000:** de 8 a 13 % na geral e de 12 a 19 % na CPU multi-thread. A causa foi uma
perturbação do host da VM durante a verificação, e não o código. O próprio aplicativo mostra a diferença entre as duas
janelas:

| Indicador do aplicativo | Calibração (7 execuções, 19:01 às 19:26) | Verificação (4 execuções, 19:47 às 20:05) |
|---|---|---|
| Testes com aviso de resultado inconsistente (CV acima de 5 % dentro da execução) | 1 a 7 de 36 | 13 a 20 de 36 |
| Maior CV dentro da execução entre os testes de CPU de 1 thread | 1,2 a 4,1 % | 7,6 a 24,6 % |

A investigação confirmou a causa:

- **O binário reproduz as referências fora dos episódios.** Às 19:52, numa execução curta de 4 testes de 1 thread,
  FFT, N-body, inteiros e ordenação ficaram a até 2 % das referências. Na execução seguinte, 15 s depois, o FFT (CV
  de 0,4 % na calibração) caiu 27 %, com a VM ociosa.
- **A vazão cai em episódios de segundos.** Uma sonda de 60 s mediu uma carga fixa de 1 thread em janelas de
  0,25 s, com a VM ociosa. A vazão ficou abaixo de 80 % da mediana em 52 das 240 janelas e chegou a 55 %.
- **A vCPU não fica parada: roda mais devagar.** O tempo roubado pelo hipervisor (*steal*) foi de só 0,2 s nesses
  60 s. Isso indica disputa por recursos físicos do host com outros convidados (núcleo ou *hyperthread*
  compartilhado, frequência, cache), que não aparece dentro da VM.
- **Os testes multi-thread são os mais sensíveis.** O intervalo vai até o fim do *worker* mais lento, então basta uma
  vCPU afetada para atrasar o conjunto.

As referências não foram ajustadas depois desta verificação. Elas foram medidas num período em que o host estava
estável e descrevem a máquina nessas condições. Numa VM compartilhada, a própria máquina de referência pode pontuar abaixo de 1000 quando o host está
disputado, e os avisos de resultado inconsistente em muitos testes indicam essa situação. Uma calibração em hardware
dedicado fica para um novo modelo (HBS-2).

## 5. Heads Android e iOS: verificação de tipos

Os projetos `HardwareBenchmark.Android` e `HardwareBenchmark.iOS` não podem ser compilados aqui (§2). O código C#
deles é compilado pelos projetos auxiliares de `scripts/mobile-typecheck/`, com:

- os pacotes de referência oficiais: `Microsoft.Android.Ref.36` 36.1.135 (`Mono.Android.dll` e demais assemblies,
  API 36, mais o analisador do SDK Android) e `Microsoft.iOS.Ref.net10.0_26.2` 26.2.10233 (`Microsoft.iOS.dll`);
- os assets Android/iOS dos mesmos pacotes e versões dos heads (`Avalonia.Android`/`Avalonia.iOS` 12.2.1,
  `net10.0-android36.0` e `net10.0-ios26.0`);
- o analisador de compatibilidade de plataforma (CA1416) na versão mínima de cada head (API 24 e iOS 15.0);
- avisos tratados como erros.

```bash
scripts/mobile-typecheck.sh
```

A verificação **não** gera APK, AAB nem IPA, e nada foi executado em dispositivo ou emulador.

### 5.1 Resultado

A primeira execução encontrou problemas reais no código dos heads, todos corrigidos:

| Head | Diagnóstico | Causa | Correção |
|---|---|---|---|
| Android | CS0119 e CS0572 | Na API .NET, `Display.Mode` é o tipo aninhado; o modo atual vem do método `GetMode()` | `display.GetMode()` |
| Android | CS8602 | `DisplayManager.GetDisplays()` pode retornar nulo | `GetDisplays() ?? []` |
| Android | CS9108 | Uma função local capturava o parâmetro `ReadOnlySpan<bool>`, o que não é permitido | Função local `static` com parâmetros |
| iOS | CA1416 (2×) | `RecommendedMaxWorkingSetSize` exige iOS 17 na API .NET, mas o código verificava iOS 16 | Verificação de iOS 17 |

Depois das correções, os dois heads compilam com **0 avisos e 0 erros**. A última verificação, ao final desta etapa e
depois da correção da §6, recompilou tudo do zero (`scripts/mobile-typecheck.sh --no-incremental`).

Um controle negativo confirmou que o CA1416 está ativo: uma chamada a `Build.SocModel` (API 31) sem verificação de
versão gerou erro CA1416 contra o mínimo API 24. O arquivo de controle foi removido em seguida.

A verificação não cobre:

- recursos e manifesto Android (aapt2), geração dos *wrappers* Java de `Activity`/`Application`, *trimming* e AOT;
- `Info.plist`, *entitlements*, *linker* e assinatura do iOS;
- o comportamento em execução, como os valores lidos da bateria, do `sysctl` ou do Metal.

## 6. Defeito encontrado e corrigido: marcação do tempo

Numa execução completa da suíte, o teste `CliTests.Run_OfOneQuickTest_StoresNothingWithNoSave_AndPrintsASealedResult`
falhou uma vez: o processo `hardwarebenchmark run` não terminou em 3 minutos. Sozinho, o mesmo comando leva 1,5 s.

**Reprodução.** O par de comandos do teste (`run` e `history list`) foi executado 300 vezes, 3 em paralelo, com a suíte
de testes rodando ao mesmo tempo como carga:

- **8 das 300 execuções de `run` travaram** e foram interrompidas pelo limite de 120 s;
- as pilhas capturadas com `dotnet-stack` mostraram o *worker* executando o kernel sem parar. Não era um *deadlock*:
  era uma iteração com repetições demais.

**Causa.** O `WorkerGroup` marcava o tempo na thread que coordena, logo depois de liberar os *workers* na barreira de
início e depois da barreira de fim. Quando o sistema suspendia essa thread logo após a liberação, o *worker* fazia
parte ou todo o trabalho antes da marcação de início. Com isso:

- no aquecimento, uma repetição podia ser medida com uma pequena fração da duração real (ou, mais raramente, com mais
  que ela). O motor então planejava repetições demais (ou de menos) para as iterações, e um teste de cerca de 3 s
  passava a levar de dezenas de segundos a vários minutos;
- com um *worker* por CPU, isso acontecia mesmo com a máquina ociosa, porque a thread que coordena disputa a CPU com
  eles (veja o A/B abaixo);
- nas iterações medidas, que duram centenas de milissegundos, o mesmo atraso pesa pouco, e o efeito nos resultados
  foi pequeno.

**Correção.** Os próprios *workers* marcam o início e o fim do seu trabalho, e o intervalo vai do primeiro início ao
último fim (`WorkerGroup.Run`). A medição de armazenamento (`IoRunner`) usa o mesmo mecanismo e foi corrigida junto.

**Verificação.**

| Verificação | Antes | Depois |
|---|---|---|
| `Runtime.WorkerGroupTests` (CPU sobrecarregada por threads ocupadas) | falhou nas 3 execuções (ex.: 2 µs medidos para 0,5 ms de trabalho) | passou nas 5 execuções |
| Estresse da CLI (300 pares, 3 em paralelo, suíte rodando como carga) | 8 travamentos | **0 travamentos**; a execução mais lenta levou 3,0 s |
| Suíte completa em loop, ao mesmo tempo que o estresse | — | 8 de 8 execuções aprovadas |

**Efeito nos resultados (A/B com a máquina ociosa).** Dezesseis testes foram executados 4 vezes com cada versão do
motor, alternadas na ordem ABBA ABBA: os 12 de CPU multi-thread, `cpu.st.integer`, `cpu.st.simd`, `mem.read.mt` e
`mem.write.mt`.

| Medida | Forma antiga | Corrigida |
|---|---|---|
| Duração de cada execução | 82 a 250 s (150 e 162 s na 1ª metade) | 50 a 57 s (54 e 57 s na 1ª metade) |
| Teste multi-thread mais longo | 179 s (`cpu.mt.sha256`) | 3,7 s |
| Repetições por iteração de `cpu.mt.aes` na 1ª execução de cada versão | 27 837 (teste de 1 min 19 s) | 915 (teste de 3 s) |
| CPU multi-thread na 1ª metade, com o host estável | +2,3 % em média (de −2 % a +10 % por teste) | base da comparação |
| CPU 1 thread e memória (controles) | sem diferença além do ruído | base da comparação |

Na 2ª metade, o host ficou mais lento durante 3 das 4 execuções, nas duas versões: a CPU multi-thread ficou de 12 a
22 % abaixo da 1ª metade. Por isso, a comparação dos resultados nessa metade não é conclusiva. Os controles não
mudaram, como esperado: com 1 thread sobra CPU para a thread que coordena, e o teste de memória sempre marcou o tempo
no próprio *worker*.

Além disso, quando a ferramenta não termina no prazo, o teste da CLI agora mostra a saída e o fim do log dela.

Como a forma de marcar o tempo mudou, as referências do HBS-1 foram medidas de novo com o motor corrigido (§4).

## 7. Não executado (limitações declaradas)

| Item | Motivo |
|---|---|
| Windows | Executado depois, num notebook (§8). O que ficou de fora lá está na §8.5. |
| macOS | Não há máquina macOS. O código compila (mesmo TFM), mas não foi executado. |
| Android e iOS | No Linux, sem SDK Android e sem macOS, houve apenas a verificação de tipos (§5). No Windows, os dois heads compilaram com os *workloads*, e o Android gerou um APK de depuração (§8.2). Nada foi executado em aparelho ou emulador. |
| GPU de hardware | A VM não tem GPU: no Linux, o motor gráfico só foi exercitado com llvmpipe, que é corretamente detectado como software e nunca pontuado. No Windows, ele rodou numa GPU NVIDIA via WGL (§8). GPUs AMD e Intel não foram exercitadas. |
| Sensores térmicos e de energia | A VM não expõe sensores. No Windows, foram lidos os sensores da GPU NVIDIA (NVML), mas não há temperatura da CPU sem driver de kernel. A lógica de parada por temperatura foi testada só com sensores simulados (§3.1). |
| Empacotamento (MSI/MSIX, DMG, AppImage/DEB, APK/AAB, IPA) | Pendente. |

## 8. Execução no Windows

Em 2026-12-11, depois da etapa no Linux, o projeto foi compilado, testado e executado num notebook com Windows. A
execução revelou sete defeitos, todos corrigidos (§8.4).

### 8.1 Ambiente

| Item | Valor |
|---|---|
| Máquina | Notebook com Intel Core Ultra 9 275HX (24 núcleos: 8 P + 16 E, sem AVX-512), 31,4 GiB de DDR5-6400 e SSD NVMe de 954 GiB (NTFS) |
| GPU | NVIDIA GeForce RTX 5070 Laptop (dedicada) e Intel Graphics (integrada). Os testes de GPU usaram o OpenGL 4.6 *core* da NVIDIA via WGL |
| Sensores | PDH (CPU, disco e GPU), NVML (temperatura, potência e *clock* da GPU NVIDIA) e bateria. Não há temperatura da CPU: o Windows não a oferece sem driver de kernel |
| Sistema | Windows 11 Home 26H2 (build 26300.10251), x64, com Hyper-V ou VBS ativo (o sistema roda na partição raiz) |
| .NET | SDK 10.0.405, runtime 10.0.16 |

### 8.2 Build e testes

```bash
dotnet build HardwareBenchmark.Desktop.slnf -c Release -p:ContinuousIntegrationBuild=true
dotnet test HardwareBenchmark.Desktop.slnf -c Release -p:ContinuousIntegrationBuild=true
```

O build terminou com 0 avisos e 0 erros, antes e depois das correções. A execução final dos testes:

| Projeto | Testes | Resultado | Duração |
|---|---:|---|---:|
| HardwareBenchmark.UnitTests | 97 | ✅ 97 aprovados | 9 s |
| HardwareBenchmark.EngineTests | 70 | ✅ 62 aprovados, 8 ignorados | 33 s |
| HardwareBenchmark.IntegrationTests | 37 | ✅ 37 aprovados | 12 s |
| **Total** | **204** | ✅ **196 aprovados, 0 falhas, 8 ignorados** | |

Os 8 testes ignorados dependem do que esta máquina não oferece:

- os 7 casos OpenGL ES de `GpuLiveTests.Scene_RendersTheSameFrameTwice_AndCoversTheImage`, porque os drivers do
  Windows não expõem OpenGL ES;
- `GpuLiveTests.SoftwareRenderer_IsRefusedUnlessAllowed`, que só roda quando o contexto é um renderizador por software.
  Aqui, o contexto é o driver da NVIDIA.

Antes das correções, a primeira execução (189 testes) teve 1 falha:
`OrchestratorTests.Cancelling_StopsPromptly_KeepsCompletedTests_AndMarksTheRest`, causada pelo defeito 1 da §8.4. Os 15
testes a mais vieram das correções.

Os heads móveis também foram verificados:

- A verificação de tipos da §5 (`scripts/mobile-typecheck.sh --no-incremental`, no Git Bash) terminou com 0 avisos e
  0 erros nos dois heads.
- O head iOS também compilou com `dotnet build`. O head Android, de início, não compilou: o *workload* Android desta
  máquina estava incompleto (erro NETSDK1147), com um manifesto cujos pacotes não estavam instalados. O problema era
  do ambiente, não do projeto. Depois de `dotnet workload update` (2026-12-14: Android 36.1.135, iOS 27.2.10029), a
  solução completa (`HardwareBenchmark.sln`, Debug) compilou com 0 avisos e 0 erros, e o head Android gerou um APK de
  depuração assinado. Nada foi instalado em aparelho ou emulador.

### 8.3 Execuções reais

| Comando | Resultado |
|---|---|
| `info` | CPU com núcleos P/E e caches; as 2 GPUs com Direct3D 12 (*feature level* 12_2) e DXR (1.2 na NVIDIA, 1.1 na Intel); contexto OpenGL 4.6 *core* da NVIDIA via WGL, classificado como *hardware*; RAM com o módulo (WMI); NVMe; placa-mãe e UEFI; 2 telas com taxa de atualização; bateria com saúde e ciclos; plano e modo de energia; "Virtual machine: no" |
| `run cpu --preset quick --no-save` | *Completed* em 23 s: os 24 testes portáveis (12 de 1 thread e 12 multi-thread) validados; caminhos acelerados SSE + FMA3, AVX2 + FMA3, AES-NI e SHA-256 do sistema; AVX-512 marcado como não suportado, no lugar dele no plano |
| `run cpu --filter cpu.mt.integer --pin-threads --json` | *Completed*, validação *Passed* e `threadAffinity: true` (`SetThreadAffinityMask`) |
| `run gpu memory storage --preset quick --no-save --storage-path … --storage-size-mib 64` | *Completed* em 1 min 27 s: 10 testes de GPU na NVIDIA (7 cenas, 2 de *compute* e a transferência), 11 de memória e 9 de armazenamento; nenhum arquivo deixado no alvo |
| `run storage --filter storage.seq.read --json` | *Completed*, com `cacheBypass` = `FILE_FLAG_NO_BUFFERING`; nenhum arquivo deixado |
| `stress cpu --duration 1 --no-save` | *Completed* (1 min), 0 erros de cálculo, veredito *PerformanceDegradation*: 75,9 % da vazão inicial, com a frequência média caindo de 4,0 para 3,0 GHz. Sem sensor de temperatura da CPU, o limite de 10 min foi aplicado |
| `monitor --duration 8s` | 63 sensores: uso e frequência de cada núcleo (24 + 24), disco (leitura, escrita e atividade), GPUs identificadas pelo nome (PDH e NVML), memória e bateria; 9 de 9 amostras em todos os sensores de uso |

O aplicativo desktop abriu e ficou estável por 15 s, com o histórico SQLite criado e só mensagens informativas no log. As
telas não foram percorridas à mão.

### 8.4 Defeitos encontrados e corrigidos

| # | Defeito | Efeito | Correção | Verificação |
|---|---|---|---|---|
| 1 | Os testes não suportados entravam na lista de resultados durante o planejamento, antes dos que rodam | Os relatórios começavam pelos testes não suportados, fora da ordem do plano. O teste de integração de cancelamento falhava em qualquer CPU sem AVX-512 (no Linux, passava porque o host tinha AVX-512) | `BenchmarkOrchestrator` ordena os resultados pela ordem do plano (ordenação estável) | `Benchmarking.OrchestratorOrderTests` (2 testes novos, que falham sem a correção); `OrchestratorTests`, 3 de 3 |
| 2 | Os nomes das instâncias PDH vinham do array formatado, que fica vazio depois de uma única coleta nos contadores de taxa (`PDH_CSTATUS_INVALID_DATA`) | No Windows, faltavam o uso e a frequência de cada núcleo e todos os sensores de disco | Nomes lidos dos valores brutos (`PdhGetRawCounterArray`), que existem desde a primeira coleta | `monitor`: 24 núcleos com uso e frequência, e leitura, escrita e atividade do disco 0 (C:) |
| 3 | O Windows credita o tempo ocioso em *ticks* de 15,625 ms: um núcleo que acorda pode creditar mais ociosidade do que o intervalo durou, ou devolver um *tick*. O PDH rejeita esses valores e, quando isso atinge o `_Total`, o array formatado falha inteiro | Nesta máquina ociosa, cada núcleo perdia parte das amostras de uso, e o uso total sumia em cerca de 1 amostra em 4, junto com todos os núcleos. A carga de fundo registrada antes de uma execução podia sair como indisponível | Uso calculado instância por instância a partir dos valores brutos, com a fórmula do contador limitada a 0–100 % (`ProcessorTime`) | Fórmula idêntica à do PDH nos 168 valores que ele aceitou numa sonda; `Platform.ProcessorTimeTests` (7 casos novos, com os valores medidos); `monitor` de 8 s: 9 de 9 amostras em todos os sensores de uso (antes, de 2 a 4 de 4 por núcleo) |
| 4 | A condição de execução considerava qualquer hipervisor uma VM, acima do veredito do provedor | Aviso falso "Running in a virtual machine" em máquina física com Hyper-V ou VBS (partição raiz) | Vale o veredito do provedor; o hipervisor só decide quando o provedor não sabe | `Benchmarking.RunConditionsTests` (6 casos novos; o da partição raiz falha sem a correção) |
| 5 | `--duration` (o mesmo analisador em `monitor` e `stress`) aceitava `nan`, `1e20` e `2000h` | O comando terminava com exceção não tratada (`ArgumentException`, `OverflowException` e `ArgumentOutOfRangeException`) | Duração validada: positiva e de no máximo 30 dias | `monitor` com os três valores e `stress` com `nan` e `1e20`: erro de uso (código 2) com mensagem |
| 6 | A CLI formatava parte dos números na cultura do sistema | Em pt-BR, separadores decimais misturados na mesma saída (`7.7 GiB` e `87,7 Wh`) | Saída da CLI na cultura invariante. O idioma padrão dos relatórios continua seguindo a cultura de interface | `info` em pt-BR: `87.7 of 90 Wh`, como os demais números |
| 7 | Sensores de mesmo nome em dispositivos diferentes, como o uso das duas GPUs | Linhas indistinguíveis nas tabelas de `info` e `monitor` e no cabeçalho do CSV | Rótulo com o dispositivo quando o nome não o contém, como a UI já fazia | `monitor`: "GPU usage — NVIDIA GeForce RTX 5070 Laptop GPU" e "GPU usage — Intel(R) Graphics" |

### 8.5 Não executado no Windows

| Item | Motivo |
|---|---|
| Telas do aplicativo desktop | Só a abertura e 15 s de estabilidade: nenhuma tela foi percorrida à mão. O teste de UI headless da §3.1 passou. |
| `stress memory`, `stress combined` e `stress gpu` | Não executados pela CLI. A carga de estresse da GPU rodou no teste automatizado `GpuLiveTests.StressWorkload_RendersAndVerifiesFrames`. |
| `compare`, `history` e `import` | Não executados à mão. `compare` e `history` rodaram nos testes de integração (`CliTests`), e a importação em `ExportImportTests`. |
| OpenGL ES e renderizador por software | Indisponíveis nesta máquina: são os 8 testes ignorados da §8.2. |
| GPU integrada Intel | Os testes de GPU rodaram na NVIDIA. |
| Temperatura e potência da CPU | O Windows não tem interface documentada em modo usuário para elas. A parada por temperatura da CPU continua testada só com sensores simulados. |
| Android em aparelho ou emulador | O APK de depuração da §8.2 foi gerado, mas não instalado. |
| Empacotamento (MSI/MSIX, ZIP) | Pendente, como na §7. |
