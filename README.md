# Onda Music

Player de música para Windows, com busca no YouTube, playlists locais,
favoritos, downloads e uma barra flutuante de reprodução.

## Executar

Baixe [Onda.exe na versão mais recente](https://github.com/buenomarcoslima/Onda-Music/releases/latest) e execute em Windows x64.
O executável inclui o .NET e não exige instalação separada do runtime.
A primeira execução precisa de internet para preparar yt-dlp, Deno e FFmpeg.

Configurações, playlists e cache ficam em `%LOCALAPPDATA%\Onda`.
Fechar a janela mantém a reprodução na bandeja; use **Sair** para encerrar.

## Recursos

- Busca de músicas e playlists, com capas quando disponíveis.
- Favoritos e playlists salvos localmente.
- Pré-carregamento da próxima música e cache de áudio.
- Decodificação durante a reprodução, com alternativa via FFmpeg.
- Barra flutuante com volume pela roda do mouse e progresso interativo.
- Controles de mídia globais e downloads de áudio e vídeo.
- Verificação de novas versões via GitHub Releases, quando configurada na compilação.

## Compilar

Instale um SDK .NET compatível com o alvo .NET 8 para Windows e execute
`COMPILAR_E_ABRIR.bat`. O resultado independente fica em `dist\Onda.exe`.
Para configurar o repositório usado nas atualizações, consulte [PUBLICAR.md](PUBLICAR.md).

Mais detalhes em [LEIA-ME.md](LEIA-ME.md).

## Créditos

Ícone de onda por [Icons8](https://icons8.com).
O projeto utiliza NAudio e .NET. yt-dlp, Deno e FFmpeg são componentes
de terceiros obtidos separadamente pelo aplicativo e possuem suas próprias licenças.

Use downloads apenas para conteúdo que você tenha permissão para baixar.
