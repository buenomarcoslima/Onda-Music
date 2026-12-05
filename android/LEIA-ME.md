# Onda para Android

Versão de celular, tablet e TV do Onda: player de música online sem conta, com favoritos, playlists e downloads.
Sem a bolinha flutuante e sem as funções de PC (bandeja, teclas de mídia, iniciar com o Windows).

## Versão 2.0 — visual novo (mesmo do Onda do PC)
- Paleta azul do logotipo, abas **Início**, **Buscar**, **Biblioteca** e **Ajustes**.
- **Início:** saudação, atalhos (Favoritos e playlists), "Tocou recentemente", "Sua semana" (mais ouvidas nos últimos 7 dias),
  "Redescubra" (favoritas sem tocar há mais de um mês) e "Suas playlists". Uma faixa conta como ouvida depois de 30 s tocando;
  o histórico vai junto ao exportar e ao sincronizar ([detalhes](../docs/formato-biblioteca.md#histórico-de-reproduções)).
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

## Atualização automática (celular, tablet e TV)
- Ao abrir, o Onda consulta em segundo plano a versão mais recente (no máximo uma vez a cada 24 h;
  sem internet, não mostra nada nem atrapalha).
- Se houver versão nova, aparece um aviso com as novidades e os botões **Atualizar agora** e **Depois**.
  "Depois" (ou o botão voltar) adia por 24 h ou até sair outra versão. Abaixo da versão mínima publicada,
  não há "Depois".
- **Atualizar agora** baixa o `Onda.apk` para o cache do app, confere o SHA-256 com o `SHA256SUMS.txt`
  da versão e abre o **instalador do Android**.
- **Não dá para atualizar 100% sozinho:** o Android sempre mostra a tela de instalação e a pessoa precisa
  confirmar. Isso é uma regra do sistema para apps fora da Play Store.
- **Na primeira vez**, o Android pede para permitir que o Onda "instale apps desconhecidos". O aviso tem o botão
  **Abrir configurações**: ative "Permitir desta fonte", volte e escolha **Atualizar agora** de novo
  (o arquivo já baixado é reaproveitado). Em algumas TVs essa opção fica em Configurações → Apps → Segurança
  ou em "Fontes desconhecidas".
- **Na TV**, o botão Atualizar agora já vem com o foco: basta apertar OK no controle remoto.
- Em **Ajustes**: versão atual, **Verificar atualizações** e, se houver, **Atualizar**.
- Favoritos, playlists e histórico ficam guardados: a atualização instala por cima.
  A exceção é a primeira instalação com a chave fixa (veja `PUBLICAR.md`), que exige desinstalar uma vez.

## Levar a biblioteca para outro aparelho
- Em **Ajustes → Biblioteca**: **Exportar biblioteca** grava favoritos e playlists num arquivo `.json` (escolha onde salvar);
  **Importar biblioteca** lê esse arquivo (do celular, da TV ou do PC) e **junta** com a biblioteca daqui. Nada é substituído.
- Vale sempre a alteração mais recente; o que foi apagado num aparelho também some no outro ao importar.
- Ao abrir pela primeira vez esta versão, o `library.json` antigo é convertido para o formato novo e uma cópia fica em
  `library.v1.bak.json`, na pasta do app. **Versões anteriores do Onda não leem o formato novo**: não volte para elas.
- **Na TV** os botões de exportar e importar não aparecem: a maioria das TVs não tem seletor de arquivos. O mesmo vale para qualquer aparelho sem ele.
- **Sincronizar pela rede** (Ajustes): um aparelho escolhe **Receber** e mostra um PIN de 6 dígitos; o outro escolhe **Enviar** e digita o PIN.
  Os dois ficam com a biblioteca juntada. A TV só recebe (mostra o PIN, não precisa digitar nada).
  Não funciona em rede de visitantes nem com isolamento de clientes. Detalhes e limitações em [docs/sincronizacao.md](../docs/sincronizacao.md).
- Formato e regras em [docs/formato-biblioteca.md](../docs/formato-biblioteca.md).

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
