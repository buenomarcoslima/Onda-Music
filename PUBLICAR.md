# Preparar uma versão pública

O repositório padrão é `buenomarcoslima/Onda-Music`, configurado em `windows/Onda.csproj`.
Uma compilação pode sobrescrevê-lo usando `GitHubRepository=usuario/repositorio`.
Não coloque tokens ou credenciais no executável. Esta integração é para releases públicas.

1. Revise os arquivos antes de publicar (o projeto é GPL-3.0, veja `LICENSE`). `bin`, `obj` e `dist`
   estão ignorados pelo Git; dados pessoais ficam fora do projeto.
2. Atualize `Version` em `windows/Onda.csproj` para cada lançamento estável, por exemplo `1.1.1`.
3. Compile usando o comando abaixo, substituindo `usuario/repositorio`:

```powershell
dotnet publish windows/Onda.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:GitHubRepository=usuario/repositorio -o dist
```

4. Crie uma GitHub Release pública, estável, marcada como latest, com tag correspondente
   à versão (`v1.1.1`) e anexe `dist/Onda.exe`. Commits e rascunhos não são atualizações.
5. Valide com uma versão anterior apontando para o mesmo repositório.

O Onda verifica uma vez ao iniciar e pelo botão em Configurações. Quando encontra
uma versão superior, informa na janela e permite abrir a página oficial da release.
Não substitui o executável automaticamente. Feche o Onda pela bandeja antes de
substituí-lo; configurações e playlists em `%LOCALAPPDATA%/Onda` são preservadas.
Falhas de rede não impedem a reprodução. Pré-releases são ignoradas.

## Publicação automática

O workflow em .github/workflows/release.yml compila no GitHub ao alterar windows/Onda.csproj na branch main. Incremente Version e atualize RELEASE_NOTES.md para cada lançamento. Ele publica o executável e seu SHA-256; versões já publicadas não são substituídas. Também pode ser iniciado manualmente pela aba Actions.

