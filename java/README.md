# HardwareBenchmark Java

A versão em **Java** do HardwareBenchmark: o mesmo motor de benchmark do app .NET, em três apps: **Android**,
**desktop** (Windows, macOS e Linux) e **iOS** (iPhone e iPad). Serve para comparar, no mesmo aparelho, o desempenho
medido por um runtime Java (ART, HotSpot ou RoboVM) com o medido pelo .NET, e para ter um benchmark que roda sem o
runtime .NET.

## Módulos

| Módulo | O que é |
|---|---|
| `core` | O motor: testes de CPU, memória, armazenamento e GPU, pontuação HBS-1 e relatório. Compilado como bytecode Java 8, que é o que o RoboVM aceita; o ART e a JVM também o executam. |
| `android` | App Android 7.0+ em Java puro (sem Kotlin nem bibliotecas AndroidX). |
| `desktop` | App para Windows, macOS e Linux: janela Swing (tema FlatLaf) e linha de comando. GPU em OpenGL pelo LWJGL. |
| `ios` | App para iPhone e iPad: interface UIKit escrita em Java, compilada antecipadamente para código nativo ARM64 pelo RoboVM (MobiVM). |

Os três apps usam o `core` sem alterações. Cada um só implementa o que depende do sistema: leitura do hardware, E/S
de disco sem o cache do sistema, contexto OpenGL e a tela.

## O que é igual ao app .NET

- **Os mesmos testes**: mesmos IDs, versões, parâmetros, unidades e validações. As respostas conhecidas (checksums
  dos kernels de CPU, cenas e cálculos da GPU) foram conferidas com o motor .NET.
- **A mesma pontuação HBS-1**, calculada com o mesmo arquivo de referências
  (`src/HardwareBenchmark.Domain/Scoring/hbs-1.references.json`).
- **Os mesmos shaders da GPU** (`src/HardwareBenchmark.Engine.Gpu/Shaders`), em OpenGL 3.3 a 4.3 e OpenGL ES 3.0 a 3.2.
- **O mesmo relatório**: formato `hb-report` versão 1, com o mesmo hash de integridade. Um relatório de qualquer app
  Java pode ser importado no app .NET, que o reconhece como íntegro e recalcula as mesmas pontuações.
- **A mesma identificação do aparelho** (fingerprint), calculada como no app .NET.
- **Os mesmos nomes** de testes, categorias e pontuações, em português e inglês (arquivos de tradução do app .NET).

O build copia esses arquivos do projeto .NET para os recursos do `core`: não existe uma segunda cópia para manter em
dia. Por isso a pasta `java` precisa ficar dentro do repositório.

## Diferenças em relação ao app .NET

Java não dá acesso a SIMD explícito, memória nativa nem a todas as chamadas de sistema que o .NET usa. O que muda:

| Área | App .NET | Apps Java |
|---|---|---|
| Memória (largura de banda, latência) | buffers em memória nativa, leituras vetoriais | arrays `long[]` no heap Java, leituras escalares de 64 bits; o tamanho fica limitado a 60 % do heap livre (o heap é o do `largeHeap` no Android, normalmente 512 MiB, e vai até metade da RAM no desktop) |
| `mem.alloc.native` | `malloc`/`free` | não suportado (os apps não têm código nativo próprio) |
| `mem.alloc.managed` | GC do .NET | GC do runtime Java (ART, HotSpot ou o Boehm GC do RoboVM) |
| `cpu.st.simd` / `cpu.mt.simd` | `Vector<T>` | o mesmo cálculo, vetorizado (ou não) pelo compilador do runtime |
| `cpu.isa.aes.*` | AES por hardware | AES da plataforma: Conscrypt/BoringSSL no Android e no iOS, o do JDK no desktop |
| Afinidade de threads | fixa as threads nos núcleos quando possível | não existe em Java |
| Armazenamento sem cache | `O_DIRECT`, `F_NOCACHE` ou `FILE_FLAG_NO_BUFFERING` | Android: `O_DIRECT` a partir do Android 8.1. Desktop: os mesmos do .NET, pelo JDK. iOS: `F_NOCACHE`. Sem eles, os testes rodam mas não pontuam, como no .NET |
| GPU no iOS | não suportada (falta um backend Metal) | também não suportada, pelo mesmo motivo |
| Testes de estresse e telemetria | sim | não incluídos |

Os apps Java não coletam o nome do computador ou do aparelho na rede (host name). O app .NET o coleta, mas o remove
dos relatórios exportados por padrão. Esse campo fica fora do hash, então isso não afeta a comparação.

## Requisitos

- **Android**: 7.0 (API 24) ou mais novo, com OpenGL ES 3.0. Os testes de computação da GPU precisam de OpenGL ES 3.1
  e a tesselação precisa de OpenGL ES 3.2; sem eles, esses testes aparecem como "Não suportado".
- **Desktop**: Windows, macOS ou Linux, em x64 ou ARM64. A GPU precisa de OpenGL 3.3 (computação: 4.3; tesselação:
  4.0). No Windows o contexto é WGL, no macOS é CGL e no Linux é EGL (precisa do `libEGL`; no Linux também dá para usar
  OpenGL ES). O macOS só oferece até OpenGL 4.1, então lá os testes de computação aparecem como "Não
  suportado", como no app .NET.
- **iOS**: iPhone ou iPad com iOS 15 ou mais novo. Sem testes de GPU.
- **Para compilar**: JDK 17 ou mais novo. O Android SDK (platform 36) só é necessário para o app Android: sem ele, o
  build deixa o módulo `android` de fora e os outros apps compilam normalmente. O app iOS só é gerado num Mac com
  Xcode.

Os comandos abaixo são do PowerShell, na pasta `java`. No macOS e no Linux, use `./gradlew` no lugar de
`.\gradlew.bat`.

## Android

### Como compilar

```powershell
cd C:\Projetos\BenchWFront\java
$env:ANDROID_HOME = "$env:LOCALAPPDATA\Android\Sdk"   # ou crie local.properties com sdk.dir
.\gradlew.bat :android:assembleRelease
```

O APK fica em `android\build\outputs\apk\release\HardwareBenchmarkJava-0.1.0-release.apk`.

### Assinatura

O build lê a chave de um `environment.json` (ignorado pelo git), no mesmo formato do app .NET
(veja `environment.example.json`):

1. `java\environment.json`, se existir;
2. senão, `src\HardwareBenchmark.Android\environment.json` (o do app .NET): os dois APKs saem assinados com a mesma chave;
3. sem nenhum dos dois, o APK release é assinado com a chave de debug (instala, mas não serve para distribuição).

A pasta do projeto mudou de `android-java` para `java`. Se você tinha um `android-java\environment.json`, mova-o para
`java\environment.json` (ou apague-o e use o do app .NET). Depois disso, a pasta `android-java` que sobrar pode ser
apagada.

### Como instalar e medir

```powershell
adb install -r android\build\outputs\apk\release\HardwareBenchmarkJava-0.1.0-release.apk
# Recomendado antes de medir: compila o app inteiro antecipadamente (AOT), como o ART faria só depois de vários usos.
adb shell cmd package compile -m speed -f io.github.hardwarebenchmark.java
```

Sem o `compile -m speed`, o ART começa interpretando e compilando aos poucos (JIT), e as primeiras execuções medem
menos do que o aparelho consegue. Use sempre o APK **release**: no APK debug o ART reduz as otimizações (o app avisa).

Para resultados repetíveis: aparelho frio, carregando, com o app em primeiro plano (o Android desacelera apps em
segundo plano) e sem outros apps abertos.

### Usando o app

1. Escolha o modo (Rápido, Padrão ou Estendido), as categorias e, para a GPU, a qualidade e a resolução.
2. Toque em **Iniciar**. A tela mostra o teste atual, o tempo decorrido e o tempo restante estimado.
3. No fim aparecem as pontuações (geral, CPU, GPU, memória, armazenamento) e o resultado de cada teste.

Cada execução é salva automaticamente em `Android/data/io.github.hardwarebenchmark.java/files/results/`.
Pelos botões **Salvar como…**, **Compartilhar** e **Relatórios salvos**, o relatório pode ir para Downloads, Drive,
e-mail, WhatsApp etc., e depois ser importado no app .NET para comparar Java e .NET no mesmo aparelho.

As pontuações só são comparáveis no mesmo modo e, na GPU, com a mesma qualidade e resolução (o relatório guarda uma
chave de comparabilidade, como no app .NET).

## Desktop (Windows, macOS e Linux)

### Como rodar e empacotar

```powershell
.\gradlew.bat :desktop:run              # abre a janela, com o JDK do build
.\gradlew.bat :desktop:jpackageImage    # app com o próprio Java, para este sistema
.\gradlew.bat :desktop:installDist      # app que usa o Java instalado (17 ou mais novo)
```

- `jpackageImage` gera `desktop\build\jpackage\HardwareBenchmarkJava\` (cerca de 70 MB, com o runtime Java junto).
  No Windows, `HardwareBenchmarkJava.exe` abre a janela e `hbjava.exe` é a linha de comando. No macOS, o app é
  `desktop/build/jpackage/HardwareBenchmarkJava.app` (a linha de comando fica em
  `HardwareBenchmarkJava.app/Contents/MacOS/hbjava`). No
  Linux, `bin/HardwareBenchmarkJava` e `bin/hbjava`. O jpackage só gera o app do sistema em que roda: para ter as três
  versões, rode-o em cada sistema. Ele precisa de um JDK com `jmods` (Temurin, Oracle, Microsoft…).
- `installDist` gera `desktop\build\install\HardwareBenchmarkJava\`, com os scripts `bin\HardwareBenchmarkJava.bat`
  (Windows) e `bin/HardwareBenchmarkJava` (macOS e Linux).

O app não é assinado: se for baixado da internet, o Windows (SmartScreen) e o macOS (Gatekeeper) pedem confirmação
na primeira execução.

### Usando a janela

1. Escolha o modo, as categorias e, para a GPU, a qualidade, a resolução e a API (Automática, OpenGL ou OpenGL ES).
2. Para o armazenamento, escolha a pasta do disco a testar (**Escolher…**; **Padrão** volta à pasta de dados do app).
   O app cria uma subpasta própria e a apaga no fim: nenhum arquivo existente é lido ou alterado. Deixe ligada a
   opção **Contornar o cache do sistema operacional**, para medir o disco e não a memória.
3. **Iniciar** roda os testes. No fim aparecem as pontuações e o resultado de cada teste, com **Salvar como…** (o
   relatório `.json`) e **Abrir pasta**. **Relatórios salvos** lista todas as execuções.

O idioma (do sistema, inglês ou português) é escolhido na própria janela.

### Linha de comando

```powershell
hbjava info                                         # hardware e sistema
hbjava run all --mode quick                         # todos os testes, no modo rápido
hbjava run cpu memory -o resultado.json             # CPU e memória, gravando também um relatório
hbjava run gpu --gpu-preset high --resolution 1080p # GPU na configuração de referência das pontuações
hbjava run storage --storage-path D:\ --storage-size-mib 4096
hbjava run all --list                               # só lista o que rodaria e o que é suportado
hbjava reports                                      # relatórios salvos
hbjava --help                                       # todos os comandos e opções (e "run --help")
```

Com o `installDist`, o comando é `HardwareBenchmarkJava` (sem argumentos, ele abre a janela). Códigos de saída: 0
sucesso, 1 erro, 2 uso inválido, 3 execução incompleta, 130 cancelada.

Os relatórios e as configurações ficam em `%LOCALAPPDATA%\HardwareBenchmark\Java` (Windows),
`~/Library/Application Support/HardwareBenchmark/Java` (macOS) ou `~/.local/share/HardwareBenchmark/Java` (Linux, ou
`$XDG_DATA_HOME`). Para usar outra pasta: `--data-dir <pasta>` ou a variável `HARDWAREBENCHMARK_JAVA_DATA_DIR`.

### Como medir

Use o app empacotado (`jpackageImage`) ou o `installDist`: os dois deixam o heap Java crescer até metade da RAM
(`-XX:MaxRAMPercentage=50`; o padrão da JVM é um quarto), e os testes de memória usam esse heap. Feche outros
programas e, em notebooks, deixe na tomada e no modo de energia de melhor desempenho.

## iOS (iPhone e iPad)

### Como compilar e rodar (num Mac com Xcode)

```bash
cd java
./gradlew :ios:launchIPhoneSimulator     # no simulador de iPhone (ou :ios:launchIPadSimulator)
./gradlew :ios:launchIOSDevice           # no iPhone ou iPad conectado
./gradlew :ios:createIPA                 # gera ios/build/robovm/HardwareBenchmarkJava.ipa
```

- O plugin do RoboVM (MobiVM 3.0.2, cerca de 60 MB) só é baixado no macOS. A primeira compilação demora alguns
  minutos, porque o RoboVM compila para código nativo todo o Java do app, inclusive a biblioteca de classes; as
  seguintes reaproveitam o cache.
- Para rodar num aparelho e para gerar o IPA é preciso um certificado e um perfil de provisionamento para o app id
  `io.github.hardwarebenchmark.java`, criados pelo Xcode ou no site Apple Developer. O RoboVM escolhe sozinho um
  certificado de desenvolvimento do chaveiro e o perfil desse app id. Para escolher outros:
  `-Probovm.iosSignIdentity="Apple Development: ..." -Probovm.iosProvisioningProfile="..."`.
- Com mais de um aparelho conectado: `-Probovm.device.udid=<UDID>`. No simulador, `-Probovm.device.name="iPhone 16"`
  escolhe o modelo.

No Windows e no Linux não é possível gerar o app iOS (ele precisa do linker e do SDK do Xcode). Lá,
`.\gradlew.bat :ios:check` compila o app e o motor contra a biblioteca de classes do RoboVM (o que confere que toda
API Java usada existe no iPhone) e roda os testes de unidade do módulo.

### Usando o app

1. Escolha o modo e as categorias (CPU, memória e armazenamento; a GPU fica desativada, com o motivo na tela).
2. Toque em **Iniciar**. A tela não apaga durante a execução. Mantenha o app aberto: o iOS suspende apps em segundo
   plano.
3. No fim aparecem as pontuações e o resultado de cada teste, com o botão **Compartilhar** (AirDrop, e-mail,
   Arquivos…).

Cada execução é salva na pasta de documentos do app, que aparece no app **Arquivos** em *No Meu iPhone › HB Java ›
Reports*. **Relatórios salvos** lista todas; tocar numa abre o compartilhamento.

### Privacidade

Seguindo as regras da Apple para as APIs que exigem justificativa, o app iOS não lê o tempo ligado do sistema
(uptime) e não grava o espaço livre do disco no relatório (só o mostra na tela). O nome que o usuário deu ao aparelho
nunca é lido. O manifesto `ios/resources/PrivacyInfo.xcprivacy` declara que não há rastreamento nem coleta de dados, e
os motivos de cada API usada: relógio do sistema (medir tempo), espaço em disco (conferir antes de gravar e mostrar ao
usuário) e datas de arquivos (a lista de relatórios).

## Testes

```powershell
.\gradlew.bat check
```

Os testes rodam na JVM do computador:

- `core`: os kernels de CPU, memória e armazenamento e a lógica da GPU, com respostas conhecidas conferidas no .NET; a
  leitura de hardware sobre um `/proc` e `/sys` simulados; a pontuação HBS-1, o JSON e o hash do relatório; uma
  execução completa do orquestrador; as traduções;
- `android`: a tela do app (Robolectric): opções, uma execução curta de verdade, o relatório salvo, compartilhado e
  exportado; e o Android Lint;
- `desktop`: a linha de comando, a leitura de hardware de Windows, macOS e Linux (sobre saídas gravadas), o acesso
  ao disco, a GPU (se houver OpenGL) e a janela (precisa de uma tela);
- `ios`: a leitura da CPU pelo `sysctl` (com os valores de um iPhone), os nomes e as configurações, além da
  compilação contra o RoboVM.

O que só pode ser medido no aparelho: a GPU (EGL no Android, WGL no Windows, CGL no macOS), o acesso ao disco sem
cache de cada sistema e todo o app iOS (precisa de um Mac e de um iPhone ou iPad).

## Estrutura

```
core/src/main/java/io/github/hardwarebenchmark/java/
  core/      medição: execução dos kernels, estatística, cancelamento
  cpu/       testes de CPU (inteiros, N-body, FFT, SGEMM, LZ77, AES, SHA-256, imagem, ray tracing, ordenação, N-Queens, SIMD)
  memory/    largura de banda, latência, acesso aleatório, alocação, integridade, varreduras de cache
  storage/   sequencial, aleatório 4K, varredura por bloco, cache do sistema, arquivos pequenos e grandes
  gpu/       cenas e computação em OpenGL e OpenGL ES, sem depender do sistema
  device/    descrição do hardware, leitura do Linux (/proc, /sys) e identificação do aparelho
  scoring/   modelo de pontuação HBS-1
  run/       orquestrador da execução e condições (bateria, temperatura, build de depuração)
  report/    JSON, relatório hb-report com hash de integridade e relatórios salvos
  ui/        sessão de execução, textos e formatação
android/     MainActivity; hardware (APIs do Android), EGL, O_DIRECT, "Salvar como…" e compartilhamento
desktop/     DesktopMain; ui (Swing), cli (linha de comando), platform (hardware de Windows, macOS e Linux),
             storage (disco sem cache), gpu (contextos WGL, CGL e EGL pelo LWJGL)
ios/         IosMain e SceneDelegate; ui (UIKit), hardware (sysctl, UIDevice, Metal), disco (F_NOCACHE);
             robovm.xml, Info.plist.xml e resources/ (ícone e manifesto de privacidade)
```
