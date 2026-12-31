<p align="center">
  <img src="docs/logo.png" width="128" alt="Logo do Visual Lume">
</p>

<h1 align="center">Visual Lume</h1>

<p align="center">
  <b>Personalização avançada para Windows 11, papéis de parede animados (.MP4), monitoramento de hardware e estúdio RGB — parte do Lume Ecosystem.</b><br>
  Dock em vidro cristal estilo macOS, barra superior, Spotlight completo, Menu Iniciar em tela cheia, Central de Controle,
  Cantos Ativos, Relógio Desktop (Mond/Anurati), HUD de hardware + clima, controle RGB de 14 efeitos e Modo Jogo automático.
  Tudo nativo em C#/.NET 10, sem telemetria, sem anúncios, sem injeção no <code>explorer.exe</code> e 100% reversível.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/vers%C3%A3o-1.11.0-8CFF1A?style=for-the-badge&labelColor=0B1016" alt="Versão 1.11.0">
  <img src="https://img.shields.io/badge/Windows-11-2B2B2B?style=for-the-badge&logo=windows" alt="Windows 11">
  <img src="https://img.shields.io/badge/idioma-pt--BR-00F0FF?style=for-the-badge&labelColor=0B1016" alt="Português do Brasil">
  <img src="https://img.shields.io/badge/Lume-Ecosystem-9B5CFF?style=for-the-badge&labelColor=0B1016" alt="Lume Ecosystem">
  <img src="https://img.shields.io/badge/pre%C3%A7o-gr%C3%A1tis-FFD34D?style=for-the-badge&labelColor=0B1016" alt="Grátis">
</p>

<p align="center">
  <a href="../../releases/latest/download/Visual-Lume-Instalador.exe"><b>⬇ Instalação Full (.exe)</b></a> &nbsp;·&nbsp;
  <a href="../../releases/latest/download/Visual-Lume-Portable.zip"><b>🎒 Versão Portable (.zip)</b></a> &nbsp;·&nbsp;
  <a href="../../releases/latest">📋 Novidades da versão</a> &nbsp;·&nbsp;
  <a href="https://github.com/Pegazuswarri0R/LumeStation">🚀 Conheça o LumeStation</a>
</p>

![Visual Lume — Painel Geral (Início Bento Grid)](docs/painel-inicio.png)

---

## Sumário
- [O que é](#o-que-é)
- [Download e instalação](#download-e-instalação)
- [Recursos](#recursos)
  - [Papéis de parede do usuário, vídeos .MP4 e busca online](#papéis-de-parede-do-usuário-vídeos-mp4-e-busca-online)
  - [Monitoramento de hardware & clima (até 3 locais)](#monitoramento-de-hardware--clima-até-3-locais)
  - [Estúdio RGB — fans, memórias RAM, placa-mãe e GPU](#estúdio-rgb--fans-memórias-ram-placa-mãe-e-gpu)
  - [Barra cristal, Dock estilo Mac e barra nativa do Windows 11](#barra-cristal-dock-estilo-mac-e-barra-nativa-do-windows-11)
  - [Menu Iniciar em tela cheia, Central de Controle, Spotlight e Cantos Ativos](#menu-iniciar-em-tela-cheia-central-de-controle-spotlight-e-cantos-ativos)
  - [Relógio Desktop (Mond / Anurati) e widgets arrastáveis](#relógio-desktop-mond--anurati-e-widgets-arrastáveis)
  - [Modo Jogo automático](#modo-jogo-automático)
  - [Atualizações automáticas com aviso na tela](#atualizações-automáticas-com-aviso-na-tela)
- [Atalhos](#atalhos)
- [Voltar ao Windows original](#voltar-ao-windows-original)
- [Segurança e privacidade](#segurança-e-privacidade)
- [Perguntas frequentes](#perguntas-frequentes)
- [Como funciona por dentro](#como-funciona-por-dentro)
- [Compilar a partir do código](#compilar-a-partir-do-código)
- [Estrutura do projeto](#estrutura-do-projeto)
- [Licença e créditos](#licença-e-créditos)

---

## O que é

O **Visual Lume** (da família **Lume Ecosystem**) transforma o visual e a produtividade do **Windows 11** em um estúdio completo, leve e totalmente transparente — **sem injetar DLLs no `explorer.exe`**, sem anúncios e sem telemetria.

Ele reúne em um único aplicativo nativo em **.NET 10 + WPF + WebView2** tudo o que você precisa para personalizar a área de trabalho, acompanhar seu PC em tempo real e controlar a iluminação do gabinete:

| Módulo | O que faz |
|---|---|
| **Painel Geral (`Início`)** | Dashboard Bento com wallpaper ativo, gauges circulares de CPU/GPU, clima, Tema/Explorer rápido, Pastas no Desktop, barra RGB e Ações Rápidas |
| **Papéis de Parede & `.MP4`** | Usa sua própria pasta local de imagens e vídeos animados atrás dos ícones (`WorkerW`) + buscador sob demanda **MotionBGs (4K .MP4)**, **Wallhaven (4K)** e **Mixkit (.MP4)** |
| **Aparência do Windows** | **Tema Claro / Escuro / Misto** do Windows 11 em 1 clique, **Explorador de Arquivos Transparente (0% a 100%)** com Vidro Acrílico DWM e **Barra de Tarefas 100% Transparente** |
| **Monitoramento & Clima** | CPU, GPU (temperatura, uso, clock, VRAM, Watts), RAM, Discos/NVMe, rotação de Fans (RPM/%) e clima para até 3 cidades |
| **Estúdio RGB** | 14 efeitos modernos em 25 FPS, controle por zona, botão **1-clique para iniciar OpenRGB SDK Server** e Gigabyte ITE USB HID |
| **Dock & Navegação** | Dock flutuante estilo Mac com lupa em 60 FPS, 4 modos de integração e ícones fixados reais + Barra Superior, Menu Iniciar Tela Cheia (`Alt+S`), Central (`Alt+A`), Spotlight (`Alt+Espaço`) e Cantos Ativos |
| **Pastas & Widgets no Desktop** | Múltiplas **Pastas/Divisões translúcidas** (*Jogos, Trabalho, Utilitários...*), **Blocos de Anotações** com sincronização **Google Drive / OneDrive**, Relógio Desktop (Mond/Anurati), HUD e Clima — estritamente no Desktop e com **prévia visual ao vivo** |
| **Modo Jogo Automático** | Detecta jogos e hiberna (ou encerra) automaticamente vídeos, sensores, RGB, transparência do Explorer e overlays para entregar 100% de FPS |
| **Atualização na Tela** | Verifica novas releases no GitHub automaticamente, exibe **notificação flutuante** no desktop e permite **clicar, baixar e instalar direto no app** (Full ou Portable) com SHA-256 preservando suas configs |

Tudo vale **ao vivo**, sem reiniciar o PC, e pode ser desfeito com **um clique**.

---

## Download e instalação

Escolha entre a **Instalação Full** (recomendada) ou a **Versão Portable** — ambas já incluem o runtime **.NET 10 completo** (não precisa instalar nada extra):

| Arquivo | O que é |
|---|---|
| [**Visual-Lume-Instalador.exe**](../../releases/latest/download/Visual-Lume-Instalador.exe) | **Instalação Full** (Inno Setup 6, autônoma com .NET 10 embutido). Não exige administrador, cria atalhos e preserva suas configurações ao atualizar. |
| [**Visual-Lume-Portable.zip**](../../releases/latest/download/Visual-Lume-Portable.zip) | **Versão Portable** (autônoma com .NET 10 embutido). Basta extrair e executar `VisuaLumeStation.exe` — todas as configurações e atalhos ficam salvos dentro da pasta `Data\`. |

1. Baixe a edição desejada (**Instalação Full** ou **Portable**).
2. Caso o Windows SmartScreen exiba **"O Windows protegeu o computador"**, clique em **Mais informações → Executar assim mesmo** (projeto open-source sem certificado pago).
3. Na instalação Full, escolha como deseja que o **Modo Jogo Automático** se comporte (Hibernar ao abrir jogos, Encerrar, ou Manter sempre ativo).
4. Abra o **Visual Lume** — na instalação Full suas configs ficam em `%LOCALAPPDATA%\VisuaLumeStation\config.json`; na Portable ficam na pasta `Data\config.json` ao lado do executável.

> **Requisito:** Windows 11 x64 com Microsoft Edge WebView2 (já incluso no Windows 11). Runtime .NET 10 já incluso nos pacotes Full e Portable.

---

## Recursos

### Papéis de parede do usuário, vídeos .MP4 e busca online

![Papéis de Parede do Usuário & Vídeos .MP4](docs/painel-wallpapers.png)

- **Zero papéis de parede embutidos:** aponte qualquer pasta do seu computador com imagens (`.jpg`, `.png`, `.webp`, `.bmp`) e vídeos animados (`.mp4`, `.webm`, `.mkv`, `.mov`).
- **Motor nativo `WorkerW`:** reproduz vídeos `.MP4` diretamente atrás dos ícones da área de trabalho com aceleração de GPU, enquadramento (`Cover`, `Contain`, `Fill`), velocidade, volume/mudo, brilho, saturação, desfoque e pausa automática em tela cheia.
- **Busca online sob demanda (MotionBGs 4K .MP4, Wallhaven 4K & Mixkit .MP4):** pesquise papéis de parede animados em 4K/1080p direto no **`motionbgs.com`** e no **Mixkit**, ou estáticos 4K no **Wallhaven**, com prévia animada ao passar o mouse e download/aplicação em 1 clique.
- **Sincronia com Tela de Bloqueio e Slideshow** configuráveis, além de botão **Restaurar Original** em 1 clique.

### Monitoramento de hardware & clima (até 3 locais)

![Monitoramento de Hardware em Tempo Real e Clima](docs/painel-monitoramento.png)

- Leitura multi-camada sem depender de apenas uma fonte: **LibreHardwareMonitorLib**, **MSI Afterburner Shared Memory** (funciona até sem Admin), **NVIDIA NVML** e contadores nativos do Windows.
- Exibe **CPU** (temperatura, uso, clock, consumo em Watts), **GPU** (temperatura, uso, clock, VRAM, Watts, fan), **RAM**, **Placa-Mãe**, **rotação de Fans (RPM / %)**, **histórico térmico ao vivo (60s)** e **Armazenamento (NVMe/SSD)**.
- **Painel Digital GAMDIAS sem ZEUS CAST:** suporte nativo Win32 USB HID para exibir temperatura em tempo real em watercoolers/gabinetes **GAMDIAS CHIONE Digital (`1B80:B53C`)**, **BOREAS P2-62D (`B53A`)**, **ATLAS Digital (`B538`)** e **BOREAS M2-51D (`B554`)**, economizando RAM e mantendo a atualização ultraleve ativa mesmo durante o Modo Jogo (com cessão automática caso o ZEUS CAST esteja aberto).
- **Monitoramento do Tempo (opcional):** adicione até **3 cidades** via Open-Meteo (sem chave e sem rastreamento), com temperatura atual, **sensação térmica**, mínima/máxima, umidade, vento e opção de exibir o widget de clima arrastável e redimensionável direto na área de trabalho.

### Estúdio RGB — fans, memórias RAM, placa-mãe e GPU

![Estúdio RGB com prévia ao vivo do gabinete e 14 efeitos](docs/painel-rgb.png)

- **14 sequências e combinações modernas:** Aurora Boreal, Onda Cyberpunk, Térmico Inteligente, Sincronia com Papel de Parede, Pulso de Áudio WASAPI, Synthwave, Plasma, Meteoro, Chuva Estelar, Matrix Lume, Arco-Íris, Respiração, Oceano e Sólido.
- **Prévia ao vivo do gabinete** + controle independente por zona (**Fans, Memórias RAM, Placa-Mãe, GPU e Fitas ARGB**) e **perfis salvos**.
- **Ponte nativa de hardware:** botão **🚀 Iniciar OpenRGB (Servidor Automático)** em 1 clique + botão **⬇ Baixar OpenRGB**, conectando automaticamente ao **OpenRGB SDK (`127.0.0.1:6742`)** em 25 FPS, além de suporte direto **Gigabyte ITE USB HID**.

### Barra cristal, Dock estilo Mac e barra nativa do Windows 11

![Aparência do Windows — Tema Claro/Escuro, Explorador Transparente (0-100%) e Barra 100% Transparente](docs/painel-aparencia.png)

- **Aparência do Windows (Tema Claro / Escuro / Misto & Explorador Transparente):** alterne instantaneamente o tema do Windows 11 (*Escuro Total*, *Claro Total* ou *Misto*) e deixe todas as janelas do **Explorador de Arquivos transparentes de `0%` a `100%`** com efeito Vidro Acrílico DWM e prévia ao vivo — zero injeção no `explorer.exe` e restauração automática garantida.

- **Dock Cristal estilo macOS:** estilos *Vidro Cristal Claro*, *Acrílico Obsidiana*, *Vidro Colorido*, *Totalmente Transparente (Apenas Ícones)* e *Sólido*, com 4 modos de integração à barra do Windows (*Substituir Barra*, *Flutuante* e *Gatilho expansível na esquerda/direita*), leitura automática dos **ícones fixados reais da Barra do Windows** (Win32 + UWP/Store), opacidade `0%–95%`, **lupa em 60 FPS**, **pulo ao clicar (Mac Bounce)**, apps abertos com ponto indicador e *Auto-Hide*.
- **Controle total granular:** ative ou desative cada animação separadamente, ou clique em **Desativar Animações (Modo Ultra Leve)**.
- **Barra de Tarefas do Windows 11 100% Transparente & Vidro Cristal:** deixa a barra de tarefas nativa do Windows 11 (22H2–26H2) em modo **Totalmente Transparente (0%)**, *Vidro Cristal (Blur)*, *Acrílico* ou *Colorido Translúcido* em todos os monitores — com opção para remover a linha superior de `1px`, restaurar fundo ao maximizar janelas e botão rápido de 1 clique. Combina a API oficial de Diagnóstico XAML do Windows (`InitializeXamlDiagnosticsEx`) com `SetWindowCompositionAttribute`, 100% opt-in e reversível em 1 clique (restaura automaticamente ao desativar, entrar em Modo Jogo ou encerrar o app).

### Menu Iniciar em tela cheia, Central de Controle, Spotlight e Cantos Ativos

- **Menu Iniciar em Tela Cheia (`Alt + S`):** estilo Launchpad com categorias automáticas, busca instantânea, ações de energia e personalização ao vivo (clique direito no fundo para escolher entre 5 estilos prontos e ajustar *Desfoque*, *Escurecer*, *Véu/Névoa*, *Cor* e *Tamanho dos ícones*).
- **Central de Controle (`Alt + A`):** Wi-Fi, Bluetooth, Modo Escuro, Modo Avião, Foco (Não Perturbe), Emojis, Desempenho Máximo, Captura, Projetar, Suspender, Bloquear, slider de **Volume + troca de saída de som**, **Brilho (WMI + DDC/CI)** e **Música Tocando Agora** com capa do álbum (WinRT SMTC).
- **Spotlight Completo (`Alt + Espaço`):** busca aplicativos, arquivos locais, configurações do Windows, comandos do Visual Lume (`github`, `atualizações`, `rgb`, `clima`), calculadora (`12*7+3`), conversões (`10 km em milhas`, `30 c em f`, `50 usd`) e Web. `Enter` abre/copia; `Ctrl + Enter` revela o arquivo na pasta.
- **Cantos Ativos (Hot Corners):** encoste o mouse em qualquer um dos 4 cantos da tela para acionar Visão das Janelas, Área de Trabalho, Notificações, Central de Controle, Menu Iniciar ou Spotlight (desativa sozinho em jogos).

### Relógio Desktop (Mond / Anurati) e widgets arrastáveis

- **Relógio Desktop:** exibe dia da semana estilizado (`S Á B A D O`), data e hora na área de trabalho com fontes embutidas (**Anurati**, **Quicksand**, **Aquatico**), qualquer fonte instalada no Windows ou arquivos `.ttf/.otf` importados por você.
- **Widgets diretamente arrastáveis (estritamente no Desktop):** Relógio Desktop, HUD de Hardware + Armazenamento, Widget de Clima (cabeçalho limpo) e **múltiplas Pastas / Divisões no Desktop** — crie quantas caixas translúcidas quiser (*Jogos*, *Trabalho*, *Utilitários*, *Design*, *Apps*, etc.) com ícone e cor personalizados, arraste atalhos (`.lnk`, `.url` da Steam/Epic, `.exe` ou pastas) para deixá-los reduzidos, transparentes e organizados em grade, sempre com opção rápida de renomear (`✎` no hover ou botão direito). Todos os widgets ficam fixados na camada do desktop e nunca cobrem outras janelas.

- **Blocos de Anotações no Desktop com Sincronização Google Drive / OneDrive:** crie quantos blocos de notas translúcidos quiser (*Notas Rápidas*, *Tarefas*, *Ideias*, *Trabalho*) com checklist rápido (`☑`), cor de destaque, opacidade, tamanho de fonte e redimensionamento livre — editáveis direto no desktop sem cobrir outras janelas, com **sincronização bidirecional automática em `.md` + JSON** na sua pasta do **Google Drive** ou **OneDrive** (acessível até pelo celular).

![Pastas & Widgets no Desktop com Visualização da Área de Trabalho ao Vivo](docs/painel-pastas.png)

![Blocos de Anotações no Desktop & Sincronização Google Drive / OneDrive](docs/painel-anotacoes.png)

### Modo Jogo automático

- Detecta jogos em execução (Steam, Epic, Xbox, Ubisoft, EA, Riot, emuladores, processos personalizados e aplicativos em tela cheia) **sem hooks invasivos** (100% seguro com anti-cheat).
- Ao entrar no jogo, hiberna automaticamente vídeos `.MP4`, sensores, RGB, cantos ativos e overlays — retomando tudo ao sair (ou encerrando o app, conforme sua escolha).

### Atualizações automáticas com aviso na tela

![Segurança, Banner de Atualização Automática na Tela e Changelog](docs/painel-atualizacoes.png)

- **Atalhos rápidos** na barra lateral (`🐙 Página no GitHub` e `↻ Verificar Atualizações`), no menu da bandeja do sistema e no Spotlight.
- **Notificação flutuante no desktop + banner no app:** ao abrir o app (e periodicamente a cada 4 horas), consulta as releases oficiais deste repositório no GitHub e exibe uma **notificação flutuante interativa** no canto inferior direito do Windows (além do banner no topo do app, botão rápido no Painel Geral e aviso na bandeja) sempre que houver uma versão nova.
- **Baixar e instalar direto do Visual Lume (Full e Portable):** clique em **⬇ Baixar e Instalar Agora** para acompanhar o progresso em tempo real (`%` e `MB`), conferir a integridade **SHA-256** e atualizar automaticamente preservando 100% das suas configurações (tanto no **Instalador Full** quanto na **Versão Portable**, preservando `.\Data\`), com reinício automático do app.

---

## Atalhos

| Atalho | Ação |
|---|---|
| `Alt + Espaço` | Abrir / fechar o **Spotlight** |
| `Alt + A` | Abrir / fechar a **Central de Controle** |
| `Alt + S` | Abrir / fechar o **Menu Iniciar em Tela Cheia** |
| `Ctrl + Enter` (no Spotlight) | Abrir o local do arquivo ou aplicativo no Explorador |
| `Botão direito` (no fundo do Menu Iniciar) | Abrir painel ao vivo de Aparência (estilos, desfoque, véu e cor) |
| `Esc` | Fechar Spotlight, Central de Controle ou Menu Iniciar |

---

## Voltar ao Windows original

Dentro da aba **Relógio, Dock & Modo Jogo**, clique em **↺ Restaurar Tudo** para:
- Restaurar o papel de parede original do Windows;
- Desativar Barra Superior, Dock Cristal, transparência da barra nativa, HUD, Clima Desktop, Relógio Desktop e inicialização automática.

Você também pode restaurar o papel de parede original diretamente pelo ícone do **Visual Lume** na bandeja do sistema.

---

## Segurança e privacidade

O Visual Lume foi construído do zero em C#/.NET 10 com foco em **privacidade e auditoria aberta**:
- **Zero telemetria e zero fingerprint:** nenhum identificador de máquina (`MachineGuid`) ou nome de usuário é coletado ou enviado.
- **Zero anúncios:** nenhum servidor de anúncios ou iframe externo.
- **Zero injeção no `explorer.exe` e zero `PowerShell -ExecutionPolicy Bypass`:** todos os controles de sistema (áudio, brilho, rádios, mídia, barra cristal) usam APIs nativas do Windows em C#.
- **Conexões de rede apenas transparentes e sob controle:** consulta de clima (somente quando ativada), busca online de wallpapers (somente quando você pesquisa) e verificação de releases no GitHub (configurável e com confirmação explícita + SHA-256).
- **CSP estrita no WebView2** e log local de diagnósticos em `%LOCALAPPDATA%\VisuaLumeStation\crash.log`.

---

## Perguntas frequentes

**O Visual Lume deixa o PC ou os jogos pesados?**
Não. O app é nativo em .NET 10 / WPF e o **Modo Jogo Automático** pausa vídeos `.MP4`, sensores, RGB e overlays assim que um jogo entra em execução, devolvendo 100% de CPU e GPU.

**Atualizar o Visual Lume apaga minhas configurações ou perfis RGB?**
Não. Suas pastas de wallpapers, posições dos widgets, estilo do Dock/Menu Iniciar e perfis RGB ficam salvos em `%LOCALAPPDATA%\VisuaLumeStation\config.json` e são preservados integralmente entre versões.

**Preciso abrir como Administrador?**
Não para usar o app normalmente (papéis de parede `.MP4`, Dock, Menu Iniciar, Central de Controle, Spotlight, Clima, GPU/RAM e OpenRGB funcionam sem Admin). Somente a leitura de alguns sensores Super I/O de ventoinhas da placa-mãe pode solicitar modo Administrador — há um botão opcional na aba *Monitoramento*.

**Como controlar todos os LEDs físicos no Estúdio RGB?**
Abra o [OpenRGB](https://openrgb.org/) e ative `SDK Server → Start Server` (porta `6742`). O Visual Lume detecta e envia as sequências automaticamente em 25 FPS (além de oferecer ponte nativa Gigabyte ITE USB HID).

---

## Como funciona por dentro

```text
Visual Lume (.NET 10 + WPF + WebView2)
   ├─ MainWindow (WebView2 + Assets/ui)   ← Painel principal (Wallpapers, Monitor, RGB, Desktop, Segurança)
   ├─ LocalMediaServer (127.0.0.1)        ← Streaming local HTTP 206 + miniaturas Shell para .MP4 e imagens
   ├─ DesktopWallpaperWindow (WorkerW)    ← Motor de papel de parede animado atrás dos ícones
   ├─ HardwareMonitorService              ← LibreHardwareMonitor + MSI Afterburner + NVIDIA NVML + Windows
   ├─ RgbEffectEngine                     ← 14 efeitos em 25 FPS → OpenRGB SDK (6742) + Gigabyte USB HID
   ├─ SystemControlService (C# Nativo)    ← Core Audio (NAudio), WMI/DDC-CI brilho, WinRT Wi-Fi/BT/SMTC
   ├─ Shell Windows (Zero DLL Injection)  ← TopBar, Crystal Dock, NativeTaskbarGlass, StartMenu,
   │                                         ControlCenter, Spotlight, HotCorners, Clock, HUD e Clima
   ├─ GameDetectorService                 ← Hibernação automática durante jogos (zero hooks)
   └─ UpdateService (GitHub Releases)     ← Checagem automática + aviso na tela + verificação SHA-256
```

---

## Compilar a partir do código

Requisitos: **.NET 10 SDK** e **Inno Setup 6** (opcional, para gerar o instalador).

```powershell
# 1. Compilar motor XAML da barra de tarefas e publicar versão Full (self-contained)
dotnet build TaskbarTap\VisuaLumeTaskbarTap.csproj -c Release
dotnet publish VisuaLumeStation.csproj -c Release -r win-x64 --self-contained true -o publish-v1.8.0-full

# 2. Gerar instalador Full (dist\Visual-Lume-1.8.0-Instalador-Full.exe)
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\VisuaLumeStation.iss
```

---

## Estrutura do projeto

| Pasta / arquivo | O que contém |
|---|---|
| `App.xaml.cs` | Ciclo de vida, instância única, bandeja do sistema, orquestração das janelas e log de falhas |
| `Assets/ui/` | Interface do painel (`index.html`, `styles.css`, `app.js`, `logo.svg`) |
| `Assets/brand/` | Ícones oficiais do **Visual Lume** (`visualume-256.png`, `visualume.ico`) |
| `Assets/fonts/` | Fontes embutidas do Relógio Desktop (`Anurati.otf`, `Quicksand.otf`, `Aquatico.otf`) |
| `Models/` | Modelos de configuração (`AppConfig.cs`), hardware (`HardwareSnapshot.cs`), RGB e wallpapers |
| `Native/Win32Interop.cs` | Interop Win32 seguro (`WorkerW`, `SetWindowCompositionAttribute`, Mica, hotkeys, fullscreen) |
| `Services/` | Motores de Wallpaper, Media Server, Hardware, RGB, OpenRGB, Clima, Modo Jogo, Hot Corners, Controle do Sistema e Updater |
| `TaskbarTap/` | Motor COM `VisuaLumeTaskbarHost` (XAML Diagnostics API oficial) para transparência real 100% na barra do Windows 11 (22H2–26H2) |
| `Windows/` | Janelas WPF: `MainWindow`, `DockWindow`, `TopBarWindow`, `StartMenuWindow`, `ControlCenterWindow`, `SpotlightWindow`, `DesktopClockWindow`, `DesktopHudWindow`, `DesktopWeatherWindow`, `DesktopWallpaperWindow` |
| `installer/VisuaLumeStation.iss` | Script do instalador Inno Setup 6 |
| `docs/` | Logo e capturas de tela da documentação |

---

## Licença e créditos

Distribuído sob a licença **MIT** — veja [LICENSE](LICENSE). Gratuito e de código aberto. Não possui afiliação com Microsoft ou Apple.

- Parte do [**Lume Ecosystem**](https://github.com/Pegazuswarri0R/LumeStation) por **Pegazuswarri0R**.
- Inspirado conceitualmente na proposta de personalização visual do [Enhancer WinOS](https://github.com/XerifeTech-code/enhancer-winos) ([Xerife Tech](http://xerifetech.com/)), reconstruído do zero em C#/.NET 10 com foco em privacidade, desempenho, papéis de parede `.MP4`, monitoramento de hardware e controle RGB.
- Bibliotecas utilizadas: [Microsoft WebView2](https://developer.microsoft.com/microsoft-edge/webview2/), [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), [NAudio](https://github.com/naudio/NAudio), [HidSharp](https://www.zer7.com/software/hidsharp) e [Inno Setup](https://jrsoftware.org/isinfo.php).
