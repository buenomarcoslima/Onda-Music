# Onda — player de música online sem conta, leve e na bandeja

## Como usar
1. Para usar em outro computador Windows x64, copie apenas **dist\Onda.exe**. O .NET está incluído; não precisa instalar o runtime. O SDK só é necessário para compilar o projeto.
2. Dê dois cliques em **COMPILAR_E_ABRIR.bat** (gera `dist\Onda.exe` e abre).
   Ou abra `Onda.csproj` no Visual Studio e rode (F5).
3. Na **primeira execução** o app baixa sozinho, para `%LOCALAPPDATA%\Onda\bin`: yt-dlp, Deno (a fonte de áudio exige um
   runtime JavaScript desde nov/2025) e FFmpeg (~200 MB no total, uma única vez). Há um aviso com barra de progresso.

A publicação é independente e não exige instalador. Configurações, playlists e cache continuam em `%LOCALAPPDATA%\Onda`; não acompanham o executável. Bibliotecas nativas do .NET são extraídas automaticamente para a pasta temporária do usuário ao executar. A primeira preparação dos componentes requer internet.

## O que faz
- **Buscar** por nome, ou colar link de vídeo/playlist da fonte de áudio. A busca por nome mostra faixas e até oito playlists online. Use **Abrir** para ver as faixas de uma playlist e dê duplo clique numa faixa para começar a tocar.
- **Qualidade de reprodução**: melhor áudio M4A/AAC disponível (até 256 kbps quando a fonte de áudio oferece), em cache local
  (limite configurável, padrão 1 GB); a próxima faixa é pré-carregada.
- **Favoritos e playlists** locais (arquivo JSON, sem conta). Playlist online pode ser salva como playlist local.
- **Início:** "Tocou recentemente", "Sua semana" (mais ouvidas nos últimos 7 dias) e "Redescubra" (favoritas sem tocar há mais
  de um mês), calculados no próprio PC. Uma faixa conta como ouvida depois de 30 s tocando; o histórico (até 180 dias) vai junto ao
  exportar e ao sincronizar ([detalhes](../docs/formato-biblioteca.md#histórico-de-reproduções)).
- **Downloads** (ícone de seta): áudio *Original* (sem reconverter = melhor qualidade possível), MP3 (até 320), M4A, FLAC,
  WAV, Opus; ou vídeo MP4/MKV/WebM na resolução que preferir (as disponíveis são detectadas). Fila com progresso,
  cancelar, tentar de novo, mostrar na pasta.
- **Ponto flutuante** no topo da tela, sobre qualquer programa (não rouba o foco). Passe o mouse: expande com
  animação com meta de 60 FPS. Use a roda do mouse sobre a barra para ajustar o volume e clique ou arraste a linha de progresso
  para avançar ou voltar na faixa. Botão direito: Abrir / Sair.
- **Bandeja**: sem CMD, sem janela. Clique = abrir; menu = Abrir, Play/Pause, Próxima, Anterior, **Sair** (encerra tudo,
  inclusive yt-dlp/ffmpeg). Fechar a janela (X) só a destrói — a música continua e a RAM é devolvida.
- Teclas de mídia do teclado funcionam globalmente. Barra de espaço = play/pause.
- Configurações: pasta de downloads, posição do ponto, iniciar com o Windows, cache, cookies do navegador (opcional,
  só se a fonte de áudio pedir verificação), atualizar yt-dlp (também automático a cada 3 dias e quando a fonte de áudio muda algo).

## Baixo consumo
Sem navegador embutido. O decoder nativo do Windows lê o M4A durante a reprodução,
evitando esperar pela conversão completa e criar um WAV temporário no caminho normal.
Se o decoder nativo não conseguir abrir a faixa, o FFmpeg é usado como alternativa.
O download inicial ainda precisa terminar; músicas em cache e a próxima faixa pré-carregada aproveitam o início mais rápido.
GC não concorrente e modo de conservação de memória;
janela principal destruída ao fechar + trim do working set; ponto recolhido não anima nem atualiza nada;
yt-dlp só roda sob demanda, com prioridade reduzida, preso a um Job Object (morre junto com o app).

## Limites conhecidos (honestos)
- Programas em **tela cheia exclusiva** (alguns jogos) escondem qualquer janela sobreposta; em janela sem borda funciona.
- Não dá para tocar vídeos com DRM/login obrigatório; use cookies do navegador para vídeos restritos por idade.
- Playlists não têm reordenação por arrastar (ainda).
- Use apenas com conteúdo que você tem permissão para baixar, respeitando direitos autorais e os termos de uso das fontes de áudio.

## Estrutura
`Core/` (sem UI, testada): yt-dlp, busca, formatos, downloads, cache, biblioteca JSON, instalador de componentes.
Raiz: WPF (janela principal, ponto flutuante, diálogos, bandeja, player).
Logs: `%LOCALAPPDATA%\Onda\logs\onda.log`.

Ícone de onda por [Icons8](https://icons8.com).

## Capas e atualizações
Playlists da busca exibem a miniatura fornecida pela fonte de áudio. Playlists locais usam
a capa da primeira faixa, atualizada ao remover ou mudar essa faixa. Sem imagem disponível,
permanece um ícone de playlist.

## Atualização automática
- Ao abrir, o Onda consulta em segundo plano a versão mais recente em buenomarcoslima/Onda-Music
  (no máximo uma vez a cada 24 h; sem internet, não mostra nada nem atrapalha).
- Se houver versão nova, aparece um aviso com as novidades e os botões **Atualizar agora** e **Depois**.
  "Depois" (ou fechar o aviso) adia por 24 h ou até sair outra versão. Se a versão instalada for
  menor que a versão mínima publicada, o botão "Depois" não aparece.
- **Atualizar agora** baixa o novo `Onda.exe` para a pasta temporária (`%TEMP%\Onda-update`), confere o SHA-256
  com o `SHA256SUMS.txt` da versão, fecha o Onda, troca o executável (guardando uma cópia até dar certo)
  e abre a versão nova. Se a troca falhar, a versão atual é mantida. Registro em `%TEMP%\Onda-update\atualizar-onda.log`.
- Configurações, playlists e cache em `%LOCALAPPDATA%\Onda` **não são tocados**.
- Se o Onda estiver numa pasta onde o Windows não deixa gravar (por exemplo `C:\Program Files`),
  o aviso explica e sugere mover o `Onda.exe` para uma pasta sua, ou baixar pela página da versão.
- Em **Configurações**: versão atual, **Verificar atualizações** e, se houver, **Atualizar**.
- O yt-dlp é atualizado à parte, sem depender da versão do Onda: sozinho a cada 3 dias, quando a fonte de áudio
  muda algo, ou pelo botão **Atualizar yt-dlp** em Configurações.
- Versões publicadas antes do 2.0.0 não trazem o `SHA256SUMS.txt`; para elas, o aviso só abre a página da versão.


## Levar a biblioteca para outro aparelho
- Em **Configurações → Biblioteca**: **Exportar biblioteca** grava favoritos e playlists num arquivo `.json`;
  **Importar biblioteca** lê esse arquivo (do PC ou do Android) e **junta** com a biblioteca daqui. Nada é substituído.
- Cada favorito, playlist e faixa guarda a data da última alteração e quem a fez; o que foi apagado fica anotado,
  para a exclusão também chegar ao outro aparelho. Vale sempre a alteração mais recente.
- Ao abrir pela primeira vez esta versão, o `library.json` antigo é convertido para o formato novo e uma cópia fica em
  `%LOCALAPPDATA%\Onda\library.v1.bak.json`. **Versões anteriores do Onda não leem o formato novo**: não volte para elas.
- Formato e regras em [docs/formato-biblioteca.md](../docs/formato-biblioteca.md).
- **Sincronizar pela rede** (Configurações): um aparelho escolhe **Receber** e mostra um PIN de 6 dígitos; o outro escolhe **Enviar** e digita o PIN.
  Os dois ficam com a biblioteca juntada. Na primeira vez em que este PC **recebe**, o Windows pode perguntar sobre o firewall:
  permita o Onda em redes privadas. Em rede pública ou de visitantes não funciona. Detalhes e limitações em [docs/sincronizacao.md](../docs/sincronizacao.md).
- Só para testes: a variável de ambiente `ONDA_DATA_DIR` troca a pasta de dados (usada por `tests/Onda.Tests`).
