# Site do Onda Music (GitHub Pages)

Página estática e sem build: HTML, CSS, um pequeno script e o logotipo.

## Estrutura

| Arquivo | Conteúdo |
|---|---|
| `index.html` | Conteúdo, seções, ícones SVG inline e mockup da interface em HTML/CSS |
| `styles.css` | Tokens de cor/tipografia e todo o estilo responsivo |
| `script.js` | Menu móvel, cabeçalho ao rolar e revelar ao rolar (com `prefers-reduced-motion`) |
| `assets/logo.png` | Logotipo do Onda (copiado de `android/app/src/main/res/drawable-nodpi/logo_onda.png`) |

Sem frameworks, sem build e sem dependências além das fontes Outfit e Work Sans
(Google Fonts, com fallback para fontes do sistema).

## Testar localmente

Abra `index.html` no navegador ou sirva a pasta:

```powershell
py -3 -m http.server 8000 --directory site
# depois abra http://localhost:8000
```

## Publicar

O workflow `.github/workflows/pages.yml` publica a pasta `site/` a cada push na
`main`. Em **Settings → Pages → Build and deployment**, escolha **Source =
GitHub Actions** uma única vez.

O site fica em `https://buenomarcoslima.github.io/Onda-Music/`.
