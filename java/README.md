# HardwareBenchmark Java (Android)

App Android nativo em **Java** (sem .NET, sem Kotlin, sem bibliotecas AndroidX), com o mesmo motor de benchmark do
HardwareBenchmark .NET. Serve para comparar, no mesmo celular, o desempenho medido pelo ART (Java) com o medido pelo
Mono (.NET), e para ter um benchmark que roda em qualquer Android 7.0+ sem o runtime .NET.

## O que é igual ao app .NET

- **Os mesmos testes**: mesmos IDs, versões, parâmetros, unidades e validações. As respostas conhecidas (checksums
  dos kernels de CPU, cenas e cálculos da GPU) foram conferidas com o motor .NET.
- **A mesma pontuação HBS-1**, calculada com o mesmo arquivo de referências
  (`src/HardwareBenchmark.Domain/Scoring/hbs-1.references.json`).
- **Os mesmos shaders da GPU** (`src/HardwareBenchmark.Engine.Gpu/Shaders`), em OpenGL ES 3.0/3.1/3.2.
- **O mesmo relatório**: formato `hb-report` versão 1, com o mesmo hash de integridade. Um relatório do app Java
  pode ser importado no app .NET, que o reconhece como íntegro e recalcula as mesmas pontuações.
- **A mesma identificação do aparelho** (fingerprint): os dois apps reconhecem o mesmo celular.
- **Os mesmos nomes** de testes, categorias e pontuações, em português e inglês (arquivos de tradução do app .NET).

O build copia esses arquivos do projeto .NET para os assets do APK: não existe uma segunda cópia para manter em dia.

## Diferenças em relação ao app .NET

Java no Android não tem acesso a SIMD explícito, memória nativa nem chamadas de sistema que o .NET usa. O que muda:

| Área | App .NET | App Java |
|---|---|---|
| Memória (largura de banda, latência) | buffers em memória nativa, leituras vetoriais | arrays `long[]` no heap Java, leituras escalares de 64 bits; o tamanho fica limitado a 60 % do heap livre (`largeHeap`, normalmente 512 MiB) |
| `mem.alloc.native` | `malloc`/`free` | não suportado (o app não tem código nativo) |
| `mem.alloc.managed` | GC do .NET | GC do ART |
| `cpu.st.simd` / `cpu.mt.simd` | `Vector<T>` | o mesmo cálculo, vetorizado (ou não) pelo compilador do ART |
| `cpu.isa.aes.*` | AES por hardware | AES da plataforma (Conscrypt/BoringSSL) |
| Afinidade de threads | fixa as threads nos núcleos quando possível | não existe em Java |
| Armazenamento | `O_DIRECT` e `posix_fadvise` | `O_DIRECT` a partir do Android 8.1; sem `posix_fadvise`. Sem `O_DIRECT`, os testes rodam mas não pontuam, como no .NET |
| Testes de estresse e telemetria | sim | não incluídos |

O app não coleta o nome do aparelho na rede (host name); o app .NET o coleta, mas o remove dos relatórios exportados
por padrão. Esse campo fica fora do hash, então isso não afeta a comparação.

## Requisitos

- Android 7.0 (API 24) ou mais novo, com OpenGL ES 3.0. Os testes de computação da GPU precisam de OpenGL ES 3.1 e a
  tesselação precisa de OpenGL ES 3.2; sem eles, esses testes aparecem como "Não suportado".
- Para compilar: JDK 17 ou mais novo e o Android SDK (platform 36). O Android Studio instala os dois.

## Como compilar (Windows, PowerShell)

```powershell
cd C:\Projetos\BenchWFront\android-java
$env:ANDROID_HOME = "$env:LOCALAPPDATA\Android\Sdk"   # ou crie local.properties com sdk.dir
.\gradlew.bat assembleRelease
```

O APK fica em `app\build\outputs\apk\release\app-release.apk`.

### Assinatura

O build lê a chave de um `environment.json` (ignorado pelo git), no mesmo formato do app .NET
(veja `environment.example.json`):

1. `android-java\environment.json`, se existir;
2. senão, `src\HardwareBenchmark.Android\environment.json` (o do app .NET): os dois APKs saem assinados com a mesma chave;
3. sem nenhum dos dois, o APK release é assinado com a chave de debug (instala, mas não serve para distribuição).

## Como instalar e medir

```powershell
adb install -r app\build\outputs\apk\release\app-release.apk
# Recomendado antes de medir: compila o app inteiro antecipadamente (AOT), como o ART faria só depois de vários usos.
adb shell cmd package compile -m speed -f io.github.hardwarebenchmark.java
```

Sem o `compile -m speed`, o ART começa interpretando e compilando aos poucos (JIT), e as primeiras execuções medem
menos do que o aparelho consegue. Use sempre o APK **release**: no APK debug o ART reduz as otimizações (o app avisa).

Para resultados repetíveis: aparelho frio, carregando, com o app em primeiro plano (o Android desacelera apps em
segundo plano) e sem outros apps abertos.

## Usando o app

1. Escolha o modo (Rápido, Padrão ou Estendido), as categorias e, para a GPU, a qualidade e a resolução.
2. Toque em **Iniciar**. A tela mostra o teste atual, o tempo decorrido e o tempo restante estimado.
3. No fim aparecem as pontuações (geral, CPU, GPU, memória, armazenamento) e o resultado de cada teste.

Cada execução é salva automaticamente em `Android/data/io.github.hardwarebenchmark.java/files/results/`.
Pelos botões **Salvar como…**, **Compartilhar** e **Relatórios salvos**, o relatório pode ir para Downloads, Drive,
e-mail, WhatsApp etc., e depois ser importado no app .NET para comparar Java e .NET no mesmo aparelho.

As pontuações só são comparáveis no mesmo modo e, na GPU, com a mesma qualidade e resolução (o relatório guarda uma
chave de comparabilidade, como no app .NET).

## Testes

```powershell
.\gradlew.bat lint testDebugUnitTest
```

Os testes rodam na JVM do computador:

- os kernels de CPU, memória, armazenamento e a lógica da GPU, com respostas conhecidas conferidas no .NET;
- a leitura de hardware sobre um `/proc` e `/sys` simulados de um Galaxy S24 Ultra;
- a pontuação HBS-1, o JSON e o hash do relatório;
- uma execução completa do orquestrador;
- a tela do app (Robolectric): opções, uma execução curta de verdade, o relatório salvo, compartilhado e exportado.

O que só pode ser medido no aparelho: GPU (OpenGL ES/EGL), `O_DIRECT` e memória compartilhada do Android.

## Estrutura

```
app/src/main/java/io/github/hardwarebenchmark/java/
  core/      medição: execução dos kernels, estatística, cancelamento
  cpu/       testes de CPU (inteiros, N-body, FFT, SGEMM, LZ77, AES, SHA-256, imagem, ray tracing, ordenação, N-Queens, SIMD)
  memory/    largura de banda, latência, acesso aleatório, alocação, integridade, varreduras de cache
  storage/   sequencial, aleatório 4K, varredura por bloco, cache do sistema, arquivos pequenos e grandes
  gpu/       cenas e computação em OpenGL ES (EGL fora da tela)
  device/    leitura de hardware (/proc, /sys e APIs do Android) e identificação do aparelho
  scoring/   modelo de pontuação HBS-1
  run/       orquestrador da execução e condições (bateria, temperatura, build de depuração)
  report/    JSON e relatório hb-report com hash de integridade
  export/    relatórios salvos, "Salvar como…" e compartilhamento
  ui/        sessão de execução, textos e formatação
  MainActivity.java
```
