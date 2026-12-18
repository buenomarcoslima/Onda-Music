# Onda Music

Player de música online, leve e sem conta, com busca online, favoritos,
playlists locais e downloads. Tem versão para **Windows** (executável portátil)
e para **Android** (celular, tablet e Android TV).

## Baixar

Os arquivos ficam na [versão mais recente](https://github.com/buenomarcoslima/Onda-Music/releases/latest).
A apresentação do projeto está no site: <https://buenomarcoslima.github.io/Onda-Music/>
(arquivos em [`site/`](site/), publicados pelo workflow `pages.yml`).

- **Windows x64:** baixe `Onda.exe` e execute. O .NET já vem incluído.
  A primeira execução precisa de internet para preparar os componentes de áudio
  (yt-dlp, Deno e FFmpeg). Configurações, playlists e cache ficam em `%LOCALAPPDATA%\Onda`.
  Fechar a janela mantém a reprodução na bandeja; use **Sair** para encerrar.
- **Android (celular, tablet e TV):** baixe `Onda.apk` e instale (permita "instalar apps desconhecidos").
  Detalhes em [android/LEIA-ME.md](android/LEIA-ME.md).
- `SHA256SUMS.txt` traz o SHA-256 dos dois arquivos, para conferir o download.

## Estrutura do repositório

| Pasta | Conteúdo |
|---|---|
| [`windows/`](windows/) | Projeto do PC (WPF, .NET 8). Detalhes em [windows/LEIA-ME.md](windows/LEIA-ME.md). |
| [`android/`](android/) | Projeto Android (Kotlin + Jetpack Compose, Media3). Detalhes em [android/LEIA-ME.md](android/LEIA-ME.md). |
| `.github/workflows/` | Compilação e publicação automáticas. |
| [`site/`](site/) | Página de apresentação (GitHub Pages), em [`site/README.md`](site/README.md). |
| [`docs/`](docs/) | Documentação técnica (por exemplo, o [formato da biblioteca](docs/formato-biblioteca.md) e a [sincronização pela rede](docs/sincronizacao.md)). |
| `tests/` | Testes do PC (`tests/Onda.Tests`) e casos compartilhados com o Android (`tests/biblioteca`, `tests/sincronizacao`). |

## Compilar

- **Windows:** com o SDK do .NET 8 (ou mais novo) instalado, execute `windows\COMPILAR_E_ABRIR.bat`.
  O executável sai em `windows\dist\Onda.exe`. Publicação de versões: [PUBLICAR.md](PUBLICAR.md).
- **Android:** com JDK 17 e o Android SDK, rode `gradlew assembleRelease` dentro de `android/`.

## Créditos e licenças

O Onda é software livre, distribuído sob a **GNU General Public License v3.0**
(texto completo em [LICENSE](LICENSE)). Isso vale para todo o repositório (Windows e Android).

Ícone de onda por [Icons8](https://icons8.com).
As bibliotecas e os componentes de terceiros, com suas licenças, estão listados em
[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Use os downloads apenas para conteúdo que você tenha permissão para baixar,
respeitando os direitos autorais e os termos de uso das fontes de áudio.
