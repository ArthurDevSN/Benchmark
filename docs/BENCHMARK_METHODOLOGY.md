# Metodologia de medição e pontuação

Modelo de pontuação **HBS-1** · suíte de testes **HB-SUITE-1** · sistema de referência **HB-REF-1** (calibrado em 2026-12-11).

Este documento descreve como cada número do HardwareBenchmark é medido, validado e convertido em pontuação. As regras
estão no código. Este texto as resume e aponta onde estão: `ExecutionProfile`, `KernelRunner`, `KernelTest`,
`SampleStatistics`, `ScoringModel` e `hbs-1.references.json`.

## 1. Princípios

1. **Nada é inventado.** Todo valor vem de uma medição feita na própria execução. Um teste que não pode rodar
   (instrução ausente, falta de espaço, GPU por software, permissão) aparece como *não suportado*, com o motivo.
   Ele não recebe valor nem pontuação.
2. **Trabalho determinístico.** As entradas são geradas por geradores pseudoaleatórios com semente fixa. O trabalho
   de um teste é idêntico em todas as plataformas e em todos os modos. Os modos mudam apenas a duração e o número de
   iterações (exceção: o tamanho do arquivo de armazenamento, ver §2.3).
3. **Resultados validados.** Cada kernel confere o próprio resultado:
   - *checksum* determinístico entre repetições;
   - comparação com uma referência em FP64;
   - releitura do padrão gravado em disco.

   Um resultado com validação falha nunca é pontuado.
4. **Portável × acelerado.** A pontuação usa apenas as implementações portáveis em C# (`WorkloadClass.Portable`),
   iguais em todas as arquiteturas. As variantes com instruções específicas (SSE/AVX/AVX2/AVX-512, NEON, AES-NI,
   SHA) são informativas: mostram o ganho do conjunto de instruções e não entram na pontuação.
5. **Versionamento explícito.**
   - Cada teste é identificado por `id@versão` (ex.: `cpu.st.integer@1`).
   - Mudou o trabalho de um teste: nova versão do teste.
   - Mudou a fórmula ou as referências: novo modelo (HBS-2).
   - Pontuações de modelos, modos ou versões de teste diferentes **nunca** são comparadas (§4).

## 2. Como um teste é medido

### 2.1 CPU e memória (`KernelRunner`)

1. **Preparação.** Os dados são alocados e inicializados por *worker*. Em seguida vem uma coleta de lixo completa, e o
   GC passa ao modo `SustainedLowLatency`.
2. **Aquecimento.** O kernel repete até completar o tempo de aquecimento do modo, com no mínimo 2 repetições. Isso
   leva o JIT ao *tier* otimizado (PGO dinâmico) e fixa a referência de determinismo.
3. **Calibração da iteração.** O número de repetições por iteração é escolhido, a partir da duração da última
   repetição do aquecimento, para durar o tempo-alvo do modo.
4. **Iterações medidas.** Cada iteração executa as mesmas repetições e é cronometrada com `Stopwatch` (relógio
   monotônico de alta resolução). O valor da iteração é *trabalho / tempo* na unidade do teste. Para latência, é
   *tempo / acesso*.
   - Os próprios *workers* marcam o tempo: o intervalo vai do início do primeiro *worker* ao fim do último.
   - A thread que coordena não marca o tempo, porque o sistema pode suspendê-la enquanto os *workers* trabalham.
     Nesse caso, o intervalo perderia parte do trabalho (veja
     [TEST_REPORT.md §6](TEST_REPORT.md#6-defeito-encontrado-e-corrigido-marcação-do-tempo)).
5. **Valor do teste** = **mediana** das iterações.

| Parâmetro | Rápido | Padrão | Estendido |
|---|---:|---:|---:|
| Aquecimento | 0,25 s | 1 s | 2 s |
| Tempo-alvo por iteração | 200 ms | 500 ms | 1 s |
| Iterações medidas | 3 | 5 | 10 |
| CV máximo antes do aviso de inconsistência | 8 % | 5 % | 5 % |
| Varredura de cache (memória) até | 64 MiB | 256 MiB | 1 GiB |

A memória é testada em buffers nativos alinhados, fora do *heap* gerenciado. Assim, a banda medida não inclui
cópias, verificação de limites nem coletas do runtime. Os testes de alocação, que medem justamente o runtime, são
separados e identificados como tal.

### 2.2 Estatística (`SampleStatistics`)

Cada teste registra as seguintes estatísticas das iterações:

- mediana, média, desvio-padrão amostral e **coeficiente de variação** (CV = desvio / média);
- mínimo, máximo e percentis;
- **intervalo de confiança de 95 %** da média, com t de Student e n−1 graus de liberdade.

Também são reportadas:

- **Inconsistência.** O CV acima do limite do modo gera o aviso *Inconsistent result*. Coletas de lixo durante as
  iterações medidas também geram aviso.
- **Outliers.** São detectados pelo z-score modificado de Iglewicz–Hoaglin (|0,6745·(x−mediana)/MAD| > 3,5). A
  detecção só ocorre com 5 ou mais amostras e só conta desvios acima de 1 % da mediana. Outliers são apenas
  reportados: a mediana já é robusta a eles.

### 2.3 Armazenamento

- **Arquivos e pasta.** Os testes usam somente arquivos criados pela própria sessão (`hb-storage-*.tmp`), numa
  pasta própria.
- **Espaço livre.** O espaço livre é verificado antes da execução, com uma reserva nunca usada de 5 % do volume
  (mínimo de 512 MiB, máximo de 10 GiB).
- **Limpeza.** Os arquivos são removidos ao terminar, ao cancelar e após uma falha. Arquivos com o mesmo prefixo
  deixados por uma queda são removidos somente após 10 minutos sem modificação.
- **I/O direto.** A leitura e a escrita contornam o cache do sistema: `O_DIRECT` no Linux e Android,
  `F_NOCACHE` no macOS e iOS, `FILE_FLAG_NO_BUFFERING` no Windows. Quando isso não é possível, o resultado traz um
  aviso.
- **Tamanho e orçamento de escrita.** O tamanho do arquivo depende do modo (128 MiB / 512 MiB / 1 GiB), assim como
  o orçamento máximo de escrita (2 / 6 / 16 GiB). Por isso, **pontuações de armazenamento só são comparáveis no
  mesmo modo**.
- **Volume em RAM.** Volumes em RAM (`tmpfs`) são medidos, mas não pontuados.
- **Tempo.** Como na CPU, os próprios *workers* de I/O marcam o tempo, do primeiro início ao último fim.

### 2.4 GPU

- **Execução.** As cenas rodam fora da tela, na resolução do *preset*, sem VSync, com aquecimento e duração fixos
  por modo.
- **Métricas.** O teste registra FPS médio, *1 % low* e *0,1 % low*, além dos percentis do tempo de quadro.
- **Renderizador por software.** Renderizadores por software (llvmpipe, SwiftShader, WARP, Microsoft Basic Render)
  são detectados pelo nome do renderizador e nunca pontuados como GPU.
- **Sem pontuação no HBS-1.** O sistema de referência não tem GPU de hardware (§5), então os testes de GPU são
  medidos e exibidos, mas não pontuados.

## 3. Pontuação HBS-1 (`ScoringModel`)

- **Teste.** A pontuação de um teste é `1000 × medido / referência`. Para métricas em que menor é melhor (latência),
  é `1000 × referência / medido`.
  - 1000 equivale ao desempenho do sistema de referência; 2000, ao dobro.
  - Só é pontuado um teste concluído, portável, com validação aprovada (ou determinística por construção), com
    valor positivo e com a mesma unidade e versão da referência.
- **Grupo** (CPU 1 thread, CPU multi-thread, Memória, Armazenamento, GPU, GPU compute). A pontuação do grupo é a
  **média geométrica** das pontuações dos testes do grupo.
  - Se faltar algum teste com referência, a pontuação do grupo é **parcial** e informa quantos testes entraram.
- **CPU.** A pontuação de CPU é `√(1 thread × multi-thread)`.
- **Geral.** A pontuação geral é a **média geométrica ponderada** dos grupos, com os pesos abaixo:

  | Grupo | Peso |
  |---|---:|
  | CPU 1 thread | 0,20 |
  | CPU multi-thread | 0,25 |
  | GPU | 0,25 |
  | Memória | 0,15 |
  | Armazenamento | 0,15 |

  - Os pesos são renormalizados sobre os grupos presentes. Um grupo ausente torna a pontuação geral **parcial** e
    é citado nas notas.
  - O GPU compute é informado à parte e não entra na pontuação geral.
- **Determinismo.** A pontuação não depende da ordem dos testes. Os mesmos resultados produzem sempre a mesma
  pontuação (há testes unitários para isso).

## 4. Comparabilidade

- **Chave de teste.** Cada resultado tem a chave `id@versão|parâmetros`. Duas medições só são comparadas se as
  chaves forem iguais.
- **Chave de pontuação.** Cada pontuação tem uma chave com o modelo (`HBS-1`), o modo e o conjunto de versões dos
  testes.
- **Comparação, histórico e regressões.** A comparação lado a lado, o histórico e a detecção de regressões recusam
  pares incompatíveis e dizem o motivo: versões de teste diferentes, modo diferente ou modelo diferente.
- **Regressões.**
  - A base de comparação é a mediana das até 5 execuções anteriores do **mesmo dispositivo** com a mesma chave.
  - Uma variação só é reportada quando supera `max(5 %, 3 × ruído)`. Para pontuações, o ruído é o CV das
    pontuações anteriores. Para testes, é o maior valor entre o CV das iterações atuais e a mediana dos CVs
    anteriores.
  - Variações de 10 % ou mais são classificadas como maiores.

## 5. Calibração HB-REF-1

### 5.1 Sistema de referência

| Item | Valor |
|---|---|
| Tipo | Máquina virtual em nuvem (convidado KVM, compartilhada) |
| CPU | Intel Xeon @ 2,30 GHz, 4 vCPU, AVX-512 |
| Memória | 15,7 GiB |
| Armazenamento | virtio-blk `/dev/vda` (256 GiB), ext4, I/O direto |
| GPU | Nenhuma de hardware (somente llvmpipe): **GPU não calibrada** |
| Sistema | Ubuntu 24.04.5 LTS, Linux 6.18.44 |
| Runtime | .NET 10.0.15 (CoreCLR, JIT em camadas com PGO dinâmico), HardwareBenchmark 0.1.0, Release |
| Modo | Padrão |

### 5.2 Procedimento

1. Foram feitas **7 execuções consecutivas** de `hardwarebenchmark run cpu memory storage --preset standard`, sem
   salvar no histórico, em 2026-12-11 das 19:01 às 19:26 UTC.
   - A máquina estava ociosa, com carga de fundo entre 0 e 0,5 %.
   - Cada execução levou de 204 a 213 s.
   - Todas as execuções terminaram com status *Completed*.
   - Os 36 testes pontuáveis foram concluídos com validação aprovada e com parâmetros idênticos nas 7 execuções.
2. A referência de cada teste é a **mediana das 7 medianas por execução**, arredondada para 4 algarismos
   significativos.
3. O **CV entre execuções** (desvio-padrão / média das 7 medianas) fica registrado com a referência. Ele mostra o
   quanto aquele teste varia neste sistema.
4. O arquivo `src/HardwareBenchmark.Domain/Scoring/hbs-1.references.json` é embutido no assembly. Os testes
   `ReferenceSetTests` verificam que:
   - cada referência corresponde a um teste portável pontuado, com a mesma unidade;
   - cada teste pontuado de CPU, memória e armazenamento tem referência;
   - o modelo e a suíte coincidem com os do código.

Uma primeira calibração, feita no mesmo dia (15:44 às 16:16 UTC) com a forma antiga de marcar o tempo, foi descartada
antes de qualquer publicação, depois da correção descrita em
[TEST_REPORT.md §6](TEST_REPORT.md#6-defeito-encontrado-e-corrigido-marcação-do-tempo). As referências atuais
foram medidas com o motor corrigido.

O efeito da correção foi medido em condições iguais, com a máquina ociosa. Dezesseis testes foram executados 4 vezes
com cada versão do motor, alternadas na ordem ABBA ABBA: os 12 de CPU multi-thread, `cpu.st.integer`, `cpu.st.simd`,
`mem.read.mt` e `mem.write.mt`.

- **Duração.** Com a forma antiga, cada execução levou de 82 a 250 s, contra 50 a 57 s com a correção.
  - Com um *worker* por CPU, a thread que coordenava disputava a CPU com eles e marcava o tempo atrasada.
  - No aquecimento, uma repetição saía medida com uma fração da duração real, e o motor planejava repetições demais.
    Em `cpu.mt.aes`, por exemplo, foram 27 837 repetições por iteração em vez de cerca de 900, e o teste levou
    1 min 19 s em vez de 3 s.
- **Resultados.** Na 1ª metade, com o host estável, a CPU multi-thread mediu em média 2 % a mais com a forma antiga
  (de −2 % a +10 % por teste), quase sempre dentro do ruído. Nas iterações medidas, que duram centenas de
  milissegundos, o mesmo atraso pesa pouco.
- **Controles.** Os testes de 1 thread e de memória não mudaram além do ruído. Com 1 thread, sobra CPU para a thread
  que coordena, e o teste de memória sempre marcou o tempo no próprio *worker*.
- **2ª metade.** O host ficou mais lento durante 3 das 4 execuções: a CPU multi-thread ficou de 12 a 22 % abaixo da
  1ª metade nas duas versões. Por isso, a comparação dos resultados nessa metade não é conclusiva.

Ou seja, mesmo com a máquina ociosa, o defeito distorcia sobretudo o planejamento e a duração dos testes. O efeito
nos valores medidos foi pequeno com o host estável.

### 5.3 Valores de referência

| Grupo | Teste | Nome | Referência | Unidade | Sentido | CV entre execuções |
|---|---|---|---:|---|---|---:|
| CPU 1 thread | `cpu.st.integer@1` | Integer arithmetic (single-core) | 2 722 | Mops/s | maior é melhor | 2,0 % |
| CPU 1 thread | `cpu.st.nbody@1` | Floating point (N-body FP64) (single-core) | 348 | Minteractions/s | maior é melhor | 1,2 % |
| CPU 1 thread | `cpu.st.fft@1` | Complex math (FFT) (single-core) | 2,368 | GFLOPS | maior é melhor | 0,4 % |
| CPU 1 thread | `cpu.st.sgemm@1` | Matrix multiplication (SGEMM) (single-core) | 35,01 | GFLOPS | maior é melhor | 2,2 % |
| CPU 1 thread | `cpu.st.compression@1` | Compression (LZ77) (single-core) | 194,7 | MB/s | maior é melhor | 0,9 % |
| CPU 1 thread | `cpu.st.aes@1` | AES-256-CTR (portable) (single-core) | 235,7 | MB/s | maior é melhor | 1,9 % |
| CPU 1 thread | `cpu.st.sha256@1` | SHA-256 (portable) (single-core) | 251,2 | MB/s | maior é melhor | 1,2 % |
| CPU 1 thread | `cpu.st.image@1` | Image processing (single-core) | 39,02 | Mpixels/s | maior é melhor | 1,6 % |
| CPU 1 thread | `cpu.st.raytrace@1` | CPU rendering (ray tracing) (single-core) | 23,99 | Mrays/s | maior é melhor | 8,2 % |
| CPU 1 thread | `cpu.st.sort@1` | Sorting (introsort) (single-core) | 15,42 | Mkeys/s | maior é melhor | 1,0 % |
| CPU 1 thread | `cpu.st.parallel@1` | Parallel tasks (N-Queens) (single-core) | 149,6 | Mnodes/s | maior é melhor | 0,9 % |
| CPU 1 thread | `cpu.st.simd@1` | SIMD vector math (Vector<T>) (single-core) | 42,88 | GFLOPS | maior é melhor | 1,1 % |
| CPU multi-thread | `cpu.mt.integer@1` | Integer arithmetic (multi-core) | 10 720 | Mops/s | maior é melhor | 2,7 % |
| CPU multi-thread | `cpu.mt.nbody@1` | Floating point (N-body FP64) (multi-core) | 1 370 | Minteractions/s | maior é melhor | 5,4 % |
| CPU multi-thread | `cpu.mt.fft@1` | Complex math (FFT) (multi-core) | 9,23 | GFLOPS | maior é melhor | 4,3 % |
| CPU multi-thread | `cpu.mt.sgemm@1` | Matrix multiplication (SGEMM) (multi-core) | 133,4 | GFLOPS | maior é melhor | 12,5 % |
| CPU multi-thread | `cpu.mt.compression@1` | Compression (LZ77) (multi-core) | 761,1 | MB/s | maior é melhor | 12,7 % |
| CPU multi-thread | `cpu.mt.aes@1` | AES-256-CTR (portable) (multi-core) | 926,9 | MB/s | maior é melhor | 18,0 % |
| CPU multi-thread | `cpu.mt.sha256@1` | SHA-256 (portable) (multi-core) | 987 | MB/s | maior é melhor | 1,3 % |
| CPU multi-thread | `cpu.mt.image@1` | Image processing (multi-core) | 151,6 | Mpixels/s | maior é melhor | 1,8 % |
| CPU multi-thread | `cpu.mt.raytrace@1` | CPU rendering (ray tracing) (multi-core) | 59,69 | Mrays/s | maior é melhor | 30,9 % |
| CPU multi-thread | `cpu.mt.sort@1` | Sorting (introsort) (multi-core) | 60,27 | Mkeys/s | maior é melhor | 2,0 % |
| CPU multi-thread | `cpu.mt.parallel@1` | Parallel tasks (N-Queens) (multi-core) | 341,3 | Mnodes/s | maior é melhor | 3,4 % |
| CPU multi-thread | `cpu.mt.simd@1` | SIMD vector math (Vector<T>) (multi-core) | 163 | GFLOPS | maior é melhor | 6,1 % |
| Memória | `mem.read.st@1` | Memory read bandwidth (single-core) | 13,63 | GB/s | maior é melhor | 14,4 % |
| Memória | `mem.read.mt@1` | Memory read bandwidth (multi-core) | 43,37 | GB/s | maior é melhor | 8,3 % |
| Memória | `mem.write.mt@1` | Memory write bandwidth (multi-core) | 26,16 | GB/s | maior é melhor | 2,2 % |
| Memória | `mem.copy.mt@1` | Memory copy throughput (multi-core) | 19,06 | GB/s | maior é melhor | 2,1 % |
| Memória | `mem.latency@1` | Memory latency (random access) | 211,8 | ns | menor é melhor | 14,6 % |
| Memória | `mem.random.mt@1` | Random access throughput (multi-core) | 249 | Mreads/s | maior é melhor | 12,0 % |
| Armazenamento | `storage.seq.read@1` | Sequential read (SEQ 1MiB QD8) | 2 016 | MB/s | maior é melhor | 28,2 % |
| Armazenamento | `storage.seq.write@1` | Sequential write (SEQ 1MiB QD8) | 2 844 | MB/s | maior é melhor | 28,9 % |
| Armazenamento | `storage.rnd4k.read.qd32@1` | Random 4K read (RND 4KiB QD32) | 67 830 | IOPS | maior é melhor | 3,5 % |
| Armazenamento | `storage.rnd4k.write.qd32@1` | Random 4K write (RND 4KiB QD32) | 70 720 | IOPS | maior é melhor | 3,5 % |
| Armazenamento | `storage.rnd4k.read.qd1@1` | Random 4K read (RND 4KiB QD1) | 25 840 | IOPS | maior é melhor | 3,9 % |
| Armazenamento | `storage.rnd4k.write.qd1@1` | Random 4K write (RND 4KiB QD1) | 24 190 | IOPS | maior é melhor | 4,6 % |

### 5.4 Limitações conhecidas (declaradas, não corrigidas por ajuste)

- **Ruído.** O sistema de referência é uma VM compartilhada.
  - 23 dos 36 testes variam menos de 5 % entre execuções.
  - Alguns testes multi-thread e de armazenamento variam bastante: até 31 % (`cpu.mt.raytrace`) e 28 a
    29 % (`storage.seq.read` e `storage.seq.write`).
  - O desempenho da própria VM varia com a disputa no host. Numa janela perturbada, a máquina de referência pontuou
    de 874 a 923 na geral (§5.5). Nessas condições, muitos testes trazem o aviso de resultado inconsistente.
  - As referências são constantes do modelo e não mudam depois de publicadas. O ruído afeta apenas quão
    representativo é o valor 1000, não a reprodutibilidade das pontuações.
- **Sem GPU.** O HBS-1 não pontua GPU. Por isso, a **pontuação geral é sempre parcial** no HBS-1: ela é calculada com
  CPU, memória e armazenamento, os pesos são renormalizados e a nota informa a ausência da GPU. A calibração de GPU
  exige um sistema de referência com GPU de hardware e será feita num novo modelo (HBS-2), sem alterar o HBS-1.
- **Armazenamento.** As referências de armazenamento correspondem ao modo Padrão (arquivo de 512 MiB). Pontuações
  de armazenamento nos modos Rápido e Estendido são calculadas com as mesmas referências, mas só são comparáveis
  dentro do mesmo modo, e a chave de pontuação garante isso.

### 5.5 Verificação

Depois da calibração, 4 execuções no modo Padrão na máquina de referência, que não entraram no cálculo, foram
pontuadas com as referências embutidas (2026-12-11, 19:47 às 20:05 UTC):

| | CPU 1 thread | CPU multi-thread | CPU | Memória | Armazenamento | Geral (parcial, sem GPU) |
|---|---:|---:|---:|---:|---:|---:|
| Mínimo | 910,2 | 811,5 | 859,4 | 887,8 | 839,4 | 874,1 |
| Mediana | 937,5 | 822,2 | 880,5 | 922,8 | 893,5 | 893,3 |
| Máximo | 966,9 | 881,9 | 918,1 | 992,5 | 1041,9 | 923,4 |

As pontuações ficaram abaixo de 1000 porque o host da VM estava perturbado durante a verificação:

- o próprio aplicativo marcou de 13 a 20 dos 36 testes como inconsistentes (CV acima de 5 % dentro da execução),
  contra 1 a 7 nas execuções de calibração;
- fora desses episódios, o mesmo binário reproduziu as referências: numa execução curta de 4 testes de 1 thread,
  todos ficaram a até 2 % delas.

A investigação está em [TEST_REPORT.md §4.1](TEST_REPORT.md#41-verificação-na-máquina-de-referência). As referências
não foram ajustadas depois desta verificação.
