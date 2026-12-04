# Velora — Desktop Customization Studio (.NET 8 / WPF)

Aplicativo desktop Windows em **C# / .NET 8 + WPF + Win32 + NAudio**, construído em arquitetura *clean-room* inspirada na engenharia reversa do Vealo.

## Como executar
- **Direto pelo executável standalone (sem precisar instalar nada):** execute `publish\Velora.exe` ou dê duplo clique em `Launch-Velora.cmd`.
- **Via código-fonte:**
  ```powershell
  & "$env:USERPROFILE\.dotnet\dotnet.exe" run --project Velora.csproj
  ```

## Módulos incluídos
1. **Temas & Superfície (`Core/Theme.cs`, `UI/MainHubWindow.cs`)**
   - 10 paletas curadas (*Midnight, Aurora, Sunset, Ocean, Black · Gold, Black · Teal, Cherry, Carbon, Mono, Paper*) + tema Customizado + **extração automática de cores do wallpaper atual**.
   - 4 estilos de superfície (*Glass/Vidro, Sólido, Neon Rim, Minimalista*), opacidade global, sombras, trava de posição e botão **Randomizar Setup**.
2. **7 Widgets Arrastáveis de Desktop (`Widgets/`)**
   - **Relógio (`ClockWidget`)**: estilos *Grand, Minimal, Split, Vertical, Anel Radial*, seleção de fonte, 24h, segundos e data.
   - **Monitor de Sistema (`SystemWidget`)**: CPU (`GetSystemTimes`), RAM (`GlobalMemoryStatusEx`), Disco, Rede ↓/↑ e Ping ICMP em estilos *Cartão, Linha, Barras*.
   - **Clima (`WeatherWidget`)**: previsão ao vivo via Open-Meteo (geolocalização por IP ou cidade manual) com gradiente de céu dinâmico dia/pôr-do-sol/noite.
   - **Calendário (`CalendarWidget`)**: grade mensal navegável, cartão de dia ou faixa semanal.
   - **Notas & Tarefas (`NotesWidget`)**: checklist interativo persistido em `%AppData%\Velora\notes.json` com adição inline direto no desktop.
   - **Player de Mídia (`PlayerWidget`, `Services/SystemMediaSessionService.cs`)**: sincronização bidirecional em tempo real com **Spotify, YouTube/Chrome/Edge, Apple Music e mídia do Windows (SMTC)** — exibe capa do álbum no disco de vinil/cartão, título, artista, barra de progresso e controles Prev/Play-Pause/Next diretos no app de origem (além da rádio online e pastas locais).
   - **Caixa de Pasta (`FolderWidget`)**: visualização rápida de qualquer pasta (ex: Desktop) em grade clicável.
3. **Efeitos Vivos no Desktop (`Overlays/EffectsOverlayWindow.cs`)**
   - Camada *click-through* transparente com partículas (*Chuva, Neve, Faíscas, Sakura, Estrelas*) + camadas combináveis **VHS (CRT/Tracking)** e **Cyber Glitch**.
4. **Visualizador de Áudio FFT (`Overlays/VisualizerOverlayWindow.cs`, `Services/AudioTapService.cs`)**
   - Captura loopback do áudio do Windows via **NAudio WASAPI** + FFT Radix-2 em 32 bandas logarítmicas (*Barras EQ, Onda, Espelho, Anel Radial, Matriz de Pontos*).
5. **Rádio Online, Música Local & Mixer de Sons Ambientes (`Services/MediaRadioService.cs`, `Services/AmbientSoundService.cs`)**
   - 8 estações de rádio curadas + suporte a pastas locais de MP3/WAV/FLAC/M4A.
   - Mixer de 8 canais com síntese DSP procedural em tempo real (*Chuva, Oceano, Vento, Lareira, Floresta, Brown Noise, Foco 40Hz, Noite*).
6. **Wallpaper & Filtros (`Services/WallpaperService.cs`)**
   - Seleção de imagem, filtros ao vivo (*Frost Blur, Saturação, Film Grain, Espelhamento*) e sincronização de tema com o wallpaper.
7. **Sistema & Skins de Cursor (`Services/SystemControls.cs`, `Services/CursorSkinService.cs`)**
   - 6 formatos de cursor vetorial/pixel (*Arrow, Comet, Shard, Halo, Neon, Pixel3D*) com **ExitGuard** que restaura o cursor padrão do Windows ao sair.
   - Ocultar/mostrar ícones do Desktop (`DefView`), Auto-Ocultar Barra de Tarefas (`SHAppBarMessage`), Modo Escuro/Transparência e Inicialização com Windows.
8. **Perfis Compartilháveis (`Core/ProfileCode.cs`)**
   - 5 presets prontos + geração/importação de códigos compactados `VELORA1-...` (**Gzip + Crockford Base32**) e pacotes `.velora` (ZIP).
