# Onda para Android

Versão de celular, tablet e TV do Onda: player de música online sem conta, com favoritos, playlists e downloads.
Sem a bolinha flutuante e sem as funções de PC (bandeja, teclas de mídia, iniciar com o Windows).

## Versão 2.0 — visual novo (mesmo do Onda do PC)
- Paleta azul do logotipo, abas **Início**, **Buscar**, **Biblioteca** e **Ajustes**.
- **Início:** saudação, atalhos (Favoritos e playlists), "Tocou recentemente" e "Suas playlists".
- **Buscar:** "Melhor resultado", playlists online em carrossel e lista de músicas.
- **Biblioteca:** Favoritos, Downloads e playlists, com filtro Tudo/Playlists e cabeçalhos grandes.
- **Um app só, três formatos:**
  - *Celular:* navegação embaixo, mini player e "Tocando agora" em tela cheia.
  - *Tablet / janela larga:* barra lateral à esquerda e mini player com anterior/próxima.
  - *TV (Android TV / Google TV):* barra lateral com itens grandes, contorno azul no item selecionado pelo
    controle remoto, botões de voltar/avançar 10 s e ícone de banner na lista de apps. O app usa
    o botão voltar do controle e as teclas de mídia (play/pause) do próprio Android.
- Na TV, para buscar: digite com o teclado da TV ou use o microfone do controle (ditado do Android TV);
  também dá para **compartilhar um link de vídeo do celular** para a TV, se ela suportar.
- Compila, mas ainda não foi testado em aparelho real (celular, tablet ou TV).

## Como gerar o APK

### Opção A — sem instalar nada (GitHub Actions)
1. O workflow fica em `.github/workflows/build-apk.yml`, na raiz do repositório, e roda a cada push que altere a pasta `android/`.
2. Abra a aba **Actions → Gerar APK → Run workflow** (ou espere o build do próprio push).
3. Quando terminar (uns 5–8 min), baixe o artefato **Onda-apk** e extraia o `app-release.apk`.
4. Copie para o celular e instale (permita "instalar apps desconhecidos" para o gerenciador de arquivos).

### Opção B — Android Studio
1. Abra esta pasta no Android Studio (versão recente) e aguarde o *Sync*.
2. **Build → Build APK(s)**, ou ligue o celular por USB (depuração USB) e clique em ▶ Run.

## O que mudou em relação ao Onda do PC
| PC | Android |
|---|---|
| yt-dlp + Deno + FFmpeg (~200 MB) | NewPipeExtractor (biblioteca dentro do app, nada para baixar) |
| NAudio + WAV temporário | Media3/ExoPlayer, com cache em disco e notificação/tela de bloqueio |
| Bandeja + teclas de mídia | Notificação de mídia, botões de fone/Bluetooth |
| Pasta de downloads configurável | Música/Onda e Filmes/Onda (aparecem na galeria e no player de música) |
| Biblioteca JSON | Mesma ideia: `library.json` dentro do app, sem conta |

Também dá para **compartilhar um link de vídeo para o Onda** (menu Compartilhar do app de vídeos ou do navegador).

## Limites honestos
- Downloads de áudio saem no formato original da fonte de áudio (M4A/AAC ou WebM/Opus). **Não há conversão para MP3/FLAC/WAV** (isso exigiria FFmpeg embutido).
- Vídeo: MP4 (H.264 + AAC) nas resoluções que a fonte oferecer, juntando áudio e vídeo sem recodificar. Sem MKV/WebM.
- Sem cookies do navegador (vídeos restritos por idade ou que exigem login não tocam).
- Se a fonte de áudio mudar algo e a busca/reprodução quebrarem, atualize a versão do extrator em `app/build.gradle.kts`
  (linha `NewPipeExtractor:v0.26.5`) para a última de https://github.com/TeamNewPipe/NewPipeExtractor/releases e gere o APK de novo.
- Uso pessoal: respeite direitos autorais e os termos de uso das fontes de áudio.
