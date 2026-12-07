# Velora — Desktop Studio (.NET 8 / WPF)

Suíte completa de personalização de área de trabalho para Windows 10/11 em **C# / .NET 8 + WPF + Win32 + WinRT (SMTC) + NAudio**.

---

## 1. Como Executar

- **Modo rápido (standalone, sem precisar instalar nada):**
  - Dê duplo clique em `Launch-Velora.cmd` ou abra diretamente `publish\Velora.exe`.
- **Pelo código-fonte (.NET 8 SDK):**
  ```powershell
  & "$env:USERPROFILE\.dotnet\dotnet.exe" run --project "C:\Users\mateu\Projects\Velora\Velora.csproj"
  ```
- **Recompilar e gerar executável standalone:**
  ```powershell
  & "$env:USERPROFILE\.dotnet\dotnet.exe" publish "C:\Users\mateu\Projects\Velora\Velora.csproj" -c Release -r win-x64 --self-contained true -o "C:\Users\mateu\Projects\Velora\publish"
  ```

> **Bandeja e Segurança (`ExitGuard`):** fechar o **Velora Hub** apenas minimiza o painel para a bandeja do sistema. Para encerrar o aplicativo por completo, clique com o botão direito no ícone **V** do Velora na bandeja e escolha **Sair do Velora**. Ao encerrar, o Velora restaura automaticamente a área útil da tela (`AppBar`), a barra de tarefas nativa do Windows, o cursor padrão e os ícones do desktop.

---

## 2. Manual de Uso — Guia por Aba do Velora Hub

### ✦ Temas & Estilo
- **10 Paletas Curadas:** clique em qualquer tema (*Midnight, Aurora, Sunset, Ocean, Black · Gold, Black · Teal, Cherry, Carbon, Mono, Paper*) para aplicar em tempo real no Hub, widgets, moldura, efeitos e cursor.
- **Extrair Tema do Wallpaper Atual:** analisa o papel de parede atual do Windows e gera automaticamente fundo e cor de destaque harmonizados.
- **Tema Customizado:** informe códigos hexadecimais (ex.: `#14182B` e `#A878FF`) e clique em **Aplicar Custom**.
- **Superfície:** alterne entre *Glass / Vidro*, *Sólido*, *Neon Rim* e *Minimalista*, ajuste a **Opacidade**, **Sombras**, **Travar posição** e **Sempre no topo**.
- **🎲 Randomizar Setup:** botão no rodapé da barra lateral que sorteia um setup visual completo em 1 clique.

---

### ⊞ Modo Moldura Unificada (Faixa Expandida / AppBar)
Localizado no topo da aba **◫ Widgets**: reúne **TaskBar + Bandeja + Arquivos Desktop + todos os Widgets** dentro de uma única moldura com divisões fixas e limpas.

- **Posição na Tela:**
  - **▲ Topo / ▼ Baixo (Faixa Fina):** faixa expandida de ponta a ponta da tela com altura fixa ajustável (`46–96 px`).
  - **◀ Esquerda / ▶ Direita:** painel lateral vertical de altura total com largura ajustável (`185–500 px`).
  - **⊞ Flutuante:** grade Bento personalizável (`Lateral 1 Col`, `Bento 2 Cols`, `Ultrawide 3 Cols`, `Faixa Horizontal`) com alça de redimensionamento na borda direita.
- **Reservar espaço na tela (AppBar):** utiliza `SHAppBarMessage` nativo do Windows para reservar a área da moldura — janelas maximizadas (Chrome, VS Code, Explorer etc.) encostam perfeitamente na moldura e **nunca ficam por cima nem por baixo dela**.
- **TaskBar fixa no centro:** na faixa horizontal, a **TaskBar** (`⊞ Iniciar`, `V Hub` e todos os aplicativos abertos/fixados com animação estilo Apple macOS Dock) fica **100% visível e travada no centro exato da tela**.
- **Ordem das Divisões:**
  - **`🪟 Tarefas 🔒 CENTRO`** permanece imutável no meio.
  - Use as setas **`‹`** e **`›`** (no Hub ou clicando em **`✎`** direto na barra) para reorganizar **Arquivos, Player, Clima, Sistema, Calendário, Notas e Relógio** livremente entre o lado **Esquerdo** e o lado **Direito**.
- **Botões rápidos na própria moldura:**
  - **`✎`**: ativa/desativa edição de ordem ao vivo.
  - **`⇄`**: alterna rapidamente entre **Topo → Baixo → Esquerda → Direita**.
  - **`▭`**: Mostrar Área de Trabalho (`Win+D`).
- **Estilos dos Widgets preservados:** alterar o estilo de cada widget (*Relógio Split/Anel/Minimal/Grand*, *Player Vinil/Cartão/Compacto*, *Clima Céu Dinâmico/Linha/Minimal*, *Sistema Barras/Cartão/Linha*, *Calendário Dia/Semana/Mês*) muda imediatamente o visual dentro da moldura mantendo a altura fixa.

---

### 📁 Arquivos Desktop (Categorias Expansíveis & Dock macOS)
Funciona tanto integrado dentro da **Moldura Unificada** quanto como widget independente (**Dock macOS**).

- **Lista limpa por tipo de arquivo:** mostra apenas ícone, nome da categoria e contador (`⚡ Apps`, `📁 Pastas`, `📕 PDF`, `📄 Docs`, `🖼 Imagens`, `🎵 Mídia`, `📦 Arquivos`, `💻 Código`, `📎 Outros`).
- **Clique para expandir:**
  - Na faixa horizontal da moldura: abre um popup de vidro logo abaixo/acima exibindo todos os itens daquela categoria com **ícones reais do Windows**.
  - Nas laterais ou no Dock independente: expande inline com rolagem horizontal suave.
- **CAT / .EXT:** alterna entre agrupamento por **Categoria** ou por **Extensão exata** (`.EXE`, `.LNK`, `.PDF`, `.PNG`, etc.).
- **No Dock independente:** arraste as alças laterais ou clique em **`↔`** para expandir até a largura máxima da tela; clique em **`▤`** para alternar entre *Dock*, *Acordeão* e *Grade*.
- **Clique direito em qualquer arquivo:** *Abrir*, *Mostrar no Explorer* e *Copiar caminho*.

---

### ◫ Widgets Individuais (quando o Modo Moldura está desativado)
Todos os widgets possuem dimensões fixas, podem ser arrastados livremente pela tela (quando destravados) e oferecem menu de contexto ao clicar com o botão direito (*Abrir Velora Hub*, *Travar/Destravar*, *Ocultar*):

1. **⏱ Relógio:** estilos *Grand, Minimal, Split, Vertical, Anel*, escolha de fonte, formato 24h, segundos e data.
2. **⚡ Monitor de Sistema:** CPU, RAM (GB e %), Disco, Rede (↓/↑) e Ping em tempo real nos layouts *Cartão*, *Linha Compacta* ou *Barras Verticais*.
3. **⛅ Clima ao Vivo:** previsão via Open-Meteo (detecção automática por IP ou cidade manual), `°C / °F` e gradiente de céu dinâmico (*Céu Dinâmico, Linha, Minimal*).
4. **📅 Calendário:** grade mensal navegável (`‹` / `›`), cartão de *Dia* ou faixa de *Semana*.
5. **📝 Notas & Tarefas:** checklist interativo salvo em `%AppData%\Velora\notes.json`; digite no campo `+ Nova nota...` e pressione **Enter** para adicionar direto pelo desktop.
6. **🎵 Player de Mídia:** sincronização bidirecional automática com **Spotify, YouTube/Chrome/Edge, Apple Music, VLC** (via Windows SMTC) exibindo capa do álbum, artista, barra de progresso e controles `⏮ ▶⏸ ⏭`; também controla a Rádio Online e pastas de músicas locais.
7. **📁 Visualizador de Desktop:** Dock expansível estilo macOS com atualização automática ao vivo (`FileSystemWatcher`).

---

### ❄ Efeitos Vivos & 〰 Visualizador de Áudio
- **Efeitos Vivos (aba `❄ Efeitos Vivos`):** camada transparente *click-through* (não bloqueia cliques) com *Chuva, Neve, Faíscas, Sakura* e *Estrelas*, com controles de densidade, velocidade e vento, combináveis com **VHS (CRT/Tracking)** e **Cyber Glitch**.
- **Visualizador FFT (aba `〰 Visualizador`):** captura o áudio do sistema via **WASAPI Loopback** em 32 bandas logarítmicas (*Barras EQ, Onda Suave, Espelho, Anel Radial, Matriz de Pontos*) com paletas *Tema, Duo, Arco-Íris* e *Monocromático*.

---

### ♫ Áudio, Spotify, Rádio & Mixer de Sons Ambientes
- **Spotify & Mídia do Windows:** exibido ao vivo no topo da aba com capa e controles rápidos.
- **Rádio Online & MP3 Local:** 8 estações curadas (*Groove Salad, Vaporwaves, Deep Space One, Drone Zone, Sonic Universe, Indie Pop, DEF CON, Lush*) + botão **📂 Pasta de MP3 Local** (`.mp3, .wav, .m4a, .flac`).
- **Mixer de Sons Ambientes (DSP em tempo real):** misture livremente 8 canais sintetizados offline (*Chuva, Oceano, Vento, Lareira, Floresta, Brown Noise, Foco 40Hz, Noite*) ou use os presets de 1 clique (*Chuva & Lareira, Foco Profundo, Noite na Praia, Zerar Mixer*).

---

### 🖼 Wallpaper
- Escolha uma imagem, aplique filtros em tempo real (**Desfoque Frost**, **Saturação**, **Film Grain**, **Espelhar**) e clique em **✨ Aplicar Filtros no Desktop** ou **🎨 Sincronizar Tema com Wallpaper**.

---

### ⚙ Sistema, Barra de Tarefas & Cursor
- **Barra de Tarefas Estilo Widget:**
  - **Estilização da Barra Nativa:** *Padrão Windows*, *Transparente*, *Acrílico (Tema)* ou *Ilha Arredondada* (cria duas ilhas separadas preservando a bandeja nativa à direita).
  - **Velora Taskbar Widget:** barra flutuante independente (com animação Apple macOS Dock, apps abertos/fixados, bandeja completa com ícones reais via `IconSnapshot`, rede, volume e notificações).
  - **Botão `↺ Restaurar Barra Nativa do Windows`:** reverte imediatamente qualquer ocultação ou recorte da barra nativa.
- **Skins de Cursor:** 6 formatos procedurais (*Seta Sleek, Cometa, Cristal, Halo Ring, Neon Outline, Pixel Retrô*) com escala ajustável e restauração automática ao sair.
- **Controles do Windows:** ocultar ícones da área de trabalho, auto-ocultar barra de tarefas, Modo Escuro, transparência nativa e iniciar com o Windows.

---

### ◈ Perfis & Códigos Compartilháveis
- **Presets Prontos:** *Midnight Focus, Aurora Zen, Cyber Sunset, Sakura Minimal* e *Carbon Studio*.
- **Códigos `VELORA1-...`:** exporte todo o seu setup em um código compacto (**Gzip + Crockford Base32**), copie para compartilhar ou cole um código recebido e clique em **Importar Código**.
- **Arquivos `.velora`:** salve e carregue backups completos do seu perfil em arquivo ZIP `.velora`.

---

## 3. Atalhos & Gestos Rápidos de Mouse

| Onde | Ação | Resultado |
|---|---|---|
| **TaskBar (Moldura ou Flutuante)** | Passar o mouse sobre os ícones | Efeito onda / lupa estilo Apple macOS Dock |
| **Ícone de app na TaskBar** | Clique esquerdo | Pulo elástico + foca ou minimiza a janela |
| **Ícone de app na TaskBar** | Clique direito | *Focar*, *Minimizar*, *Fixar/Desafixar*, *Fechar* |
| **Ícone da Bandeja (`⌃` ou inline)** | Clique esquerdo | Abre/restaura o aplicativo em segundo plano |
| **Ícone da Bandeja (`⌃` ou inline)** | Clique direito | Abre diretamente o **menu nativo original** do próprio aplicativo (Steam, NVIDIA, PowerToys, OneDrive, OpenRGB, Spotify, etc.) |
| **Ícone de Volume (`🔊`)** | Rolar rodinha do mouse | Aumenta / diminui o volume master do Windows |
| **Ícone de Volume (`🔊`)** | Clique esquerdo / direito | Mutar áudio / Abrir Configurações Rápidas (`Win+A`) |
| **Ícone de Rede (`🌐/📶`)** | Clique esquerdo | Abre Configurações Rápidas do Windows (`Win+A`) |
| **Relógio ou Sino (`🔔`)** | Clique esquerdo | Abre Notificações e Calendário (`Win+N`) |
| **Faixas horizontais / Arquivos** | Rolar rodinha do mouse | Rolagem horizontal suave |
| **Widget Player (Rádio/Local)** | Rolar rodinha do mouse | Ajusta volume da rádio/música local |
| **Qualquer Widget (destravado)** | Arrastar com botão esquerdo | Reposiciona e salva automaticamente |

---

## 4. Arquivos de Dados e Recuperação

- **Configurações salvas:** `%AppData%\Velora\config.json`
- **Notas salvas:** `%AppData%\Velora\notes.json`
- **Cache de wallpapers filtrados:** `%AppData%\Velora\walls\`
- **Restaurar tudo ao padrão do Windows:** clique em **🛡 Restaurar Ícones, Barra de Tarefas e Cursor** na aba **⚙ Sistema & Cursor** (ou pelo menu da bandeja do sistema).
