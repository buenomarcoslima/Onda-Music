# Publicar uma versão

Uma única tag `vX.Y.Z` publica o Windows e o Android com o mesmo número de versão.
O workflow `.github/workflows/release.yml` compila o `Onda.exe` e o `Onda.apk` e cria a Release com:

| Arquivo | Conteúdo |
|---|---|
| `Onda.exe` | Executável independente para Windows x64 (.NET incluído) |
| `Onda.apk` | App Android (celular, tablet e TV), assinado com a chave fixa |
| `SHA256SUMS.txt` | SHA-256 dos dois arquivos acima |
| `update.json` | `version`, `minVersion` e `notes` (lido pela atualização automática) |

O repositório padrão das atualizações é `buenomarcoslima/Onda-Music`, configurado em `windows/Onda.csproj`
(PC) e em `android/app/src/main/java/com/onda/player/Updater.kt` (Android).

Os apps consultam a Release *latest* (rascunhos e pré-versões são ignorados), leem `update.json` e
só instalam o arquivo novo se o SHA-256 bater com o `SHA256SUMS.txt`. Por isso os quatro arquivos
precisam estar sempre juntos na Release, com esses nomes.
Não coloque tokens ou credenciais no executável nem no APK.

## Passo a passo de cada versão

1. Escreva as novidades em `RELEASE_NOTES.md`. O título precisa citar a versão
   (por exemplo `# Onda Music 2.1.0`); sem isso o workflow para, para não publicar notas antigas.
2. Se quiser obrigar todo mundo abaixo de uma versão a atualizar, coloque essa versão em
   `MIN_VERSION.txt` (por exemplo `2.1.0`). `0.0.0` significa que ninguém é obrigado.
3. Faça commit e push dessas mudanças na `main`.
4. Crie e envie a tag:

   ```powershell
   git tag v2.1.0
   git push origin v2.1.0
   ```

5. Acompanhe na aba **Actions**. Em uns 10 minutos a Release aparece como *latest*.
   Uma tag que já tem Release não é republicada: crie uma versão nova.

### Números de versão
- O formato é `X.Y.Z`, com `Y` e `Z` até 99.
- O Windows usa a versão da tag no executável.
- O Android usa a versão da tag como `versionName`, e o `versionCode` é calculado assim:
  `X*10000 + Y*100 + Z` (2.0.0 → 20000, 2.1.3 → 20103). Ele sempre cresce junto com a versão,
  que é o que o Android exige para aceitar a atualização.
- Sem tag (compilação local), o Android usa a versão padrão de `android/app/build.gradle.kts`
  e o Windows a de `windows/Onda.csproj`.

## Chave de assinatura do Android

O Android só aceita instalar uma atualização por cima se ela tiver sido assinada com **a mesma chave**.
Por isso o Onda usa uma chave fixa (`onda-release.jks`), guardada **fora do repositório**.

> **Guarde backup da chave e da senha.** Se a chave se perder, nenhuma versão nova
> poderá ser instalada por cima: todo mundo terá que desinstalar e perder os dados do app.

> **Aviso para quem já instalou:** versões antigas foram assinadas com uma chave de teste,
> que mudava a cada compilação. Na primeira instalação com a chave fixa, é preciso
> **desinstalar o Onda uma vez** (favoritos e playlists do celular serão apagados). Depois disso,
> as atualizações instalam por cima normalmente.

### Guardar a chave como segredo do GitHub (uma vez só)

1. No GitHub, abra o repositório → **Settings** → **Secrets and variables** → **Actions**.
2. Clique em **New repository secret** e crie os quatro segredos abaixo:

   | Nome | Valor |
   |---|---|
   | `ONDA_KEYSTORE_BASE64` | O conteúdo inteiro do arquivo `onda-release.jks.base64.txt` (a chave em texto base64) |
   | `ONDA_KEYSTORE_PASSWORD` | A senha da chave |
   | `ONDA_KEY_ALIAS` | `onda` |
   | `ONDA_KEY_PASSWORD` | A senha da chave (a mesma) |

3. Pronto. Os segredos não aparecem em logs nem para quem vê o repositório.
   O workflow recria a chave só durante a compilação e a apaga em seguida.

Para gerar o base64 de novo a partir do `.jks`:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("onda-release.jks")) | Set-Content -NoNewline onda-release.jks.base64.txt
```

### Compilar assinado no seu PC

Crie `android/keystore.properties` (ignorado pelo Git):

```properties
storeFile=D:/caminho/para/onda-release.jks
storePassword=SENHA
keyAlias=onda
keyPassword=SENHA
```

Sem esse arquivo, o APK local sai assinado com a chave de teste e não instala por cima da versão oficial.

## Compilação automática do Android

O workflow `build-apk.yml` compila o APK a cada push que altera `android/`, só para conferir
que o projeto compila. Esse APK usa a chave de teste e serve apenas para testes.
