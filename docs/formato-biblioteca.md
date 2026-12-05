# Formato da biblioteca do Onda (versão 2)

Favoritos e playlists ficam num único arquivo JSON, igual no PC e no Android:

- **PC:** `%LOCALAPPDATA%\Onda\library.json`
- **Android:** `library.json` dentro da pasta privada do app

O mesmo formato é usado por **Ajustes → Exportar biblioteca / Importar biblioteca** e pela
[sincronização pela rede](sincronizacao.md).
Importar **junta** o arquivo com a biblioteca do aparelho; nunca a substitui.

A lógica está em `windows/Core/LibraryFormat.cs` e em
`android/app/src/main/java/com/onda/player/LibraryFormat.kt`. As duas passam pelos mesmos
casos de teste em `tests/biblioteca/`.

## Exemplo

```json
{
  "format": "onda-library",
  "schemaVersion": 2,
  "deviceId": "pc-3f9a1c0b7d2e",
  "updatedAt": "2026-12-05T18:00:00.000Z",
  "favorites": {
    "items": [
      {
        "track": { "id": "abc123", "title": "Nome da faixa", "channel": "Artista", "duration": 215 },
        "addedAt": "2026-12-01T10:00:00.000Z",
        "updatedAt": "2026-12-01T10:00:00.000Z",
        "deviceId": "pc-3f9a1c0b7d2e"
      }
    ],
    "tombstones": [
      { "id": "xyz789", "deletedAt": "2026-12-02T09:00:00.000Z", "deviceId": "android-51c2e8a09f44" }
    ]
  },
  "playlists": [
    {
      "id": "6c1e…",
      "name": "Treino",
      "createdAt": "2026-11-20T08:00:00.000Z",
      "updatedAt": "2026-11-21T08:00:00.000Z",
      "deviceId": "pc-3f9a1c0b7d2e",
      "items": [ { "track": { "…": "…" }, "addedAt": "…", "updatedAt": "…", "deviceId": "…" } ],
      "tombstones": [ { "id": "…", "deletedAt": "…", "deviceId": "…" } ]
    }
  ],
  "playlistTombstones": [ { "id": "…", "deletedAt": "…", "deviceId": "…" } ]
}
```

## Campos

| Campo | Significado |
|---|---|
| `format`, `schemaVersion` | Sempre `"onda-library"` e `2`. Identificam o arquivo. |
| `deviceId` | Aparelho que gravou o arquivo (`pc-` ou `android-` + 12 caracteres, criado na primeira execução). |
| `updatedAt` | Quando o arquivo foi gravado. Só informativo. |
| `track` | `id` da faixa na fonte de áudio, título, canal e duração em segundos. |
| `addedAt` | Quando o item entrou. Define a ordem de exibição. |
| `updatedAt` (item ou playlist) | Última alteração. Decide quem vence na junção. Na playlist, muda ao renomear. |
| `deviceId` (item, playlist, tombstone) | Aparelho que fez essa alteração. Desempata datas iguais. |
| `tombstones` | Itens apagados, com a data. Servem para a exclusão chegar aos outros aparelhos. |
| `playlistTombstones` | Playlists apagadas. |

Datas em ISO 8601, sempre em UTC (`Z`), com milissegundos.

## Ordem de exibição

- Favoritos: `addedAt` do mais novo para o mais antigo.
- Playlists: `createdAt` do mais antigo para o mais novo.
- Faixas de uma playlist: `addedAt` do mais antigo para o mais novo.

Empates são resolvidos pelo ID, em ordem de texto.

## Regras da junção (importar)

1. **União por ID.** Tudo que existe só de um lado fica.
2. **Mesmo ID dos dois lados:** vence o `updatedAt` mais novo. Datas iguais: vence o `deviceId`
   maior em ordem de texto, para os dois aparelhos chegarem ao mesmo resultado.
3. **Item × tombstone:** o tombstone vence só se for **mais novo** que o `updatedAt` do item.
   Datas iguais: o item fica. Readicionar algo depois de apagar o traz de volta.
4. **Playlist × tombstone de playlist:** o tombstone vence se for mais novo que a última alteração
   da playlist (maior data entre o nome, as faixas e as faixas removidas). Assim, uma playlist
   alterada num aparelho depois de ter sido apagada no outro continua existindo.
5. **Playlist nos dois lados:** o nome vem do lado com `updatedAt` mais novo; as faixas são juntadas
   pelas regras 1 a 3; `createdAt` fica com a data mais antiga.
6. O resultado mantém o `deviceId` do aparelho que importou. Importar o mesmo arquivo de novo não muda nada.

## Limpeza de tombstones

Ao gravar, tombstones com mais de **1 ano** são descartados. Se ainda passarem de **5.000** no total,
os mais antigos saem. Um aparelho que ficar mais de um ano sem trocar a biblioteca pode, por isso,
trazer de volta algo que foi apagado nos outros.

## Migração do formato antigo

Arquivos sem `"format": "onda-library"` mas com `favorites` ou `playlists` em lista são o formato antigo
(PC até 2.0.x e Android até 2.0.x). Na primeira abertura:

- o arquivo antigo é copiado para `library.v1.bak.json`, na mesma pasta;
- as datas são criadas a partir do momento da migração, separadas por 1 milissegundo,
  para manter exatamente a ordem que aparecia antes;
- IDs repetidos são descartados (fica o primeiro);
- o arquivo é regravado no formato 2.

Um arquivo antigo também pode ser **importado**: ele é convertido da mesma forma e juntado.

Se o arquivo não puder ser lido, ele é copiado para `library.json.corrompido` e o app começa com a biblioteca vazia.

## Limitações conhecidas

- **Relógio do aparelho.** As regras usam o relógio de cada aparelho. Se um deles estiver com a hora
  muito errada, as alterações dele podem vencer ou perder indevidamente.
- **Versões antigas do app não leem o formato 2.** Depois de atualizar, não volte para uma versão anterior.
  Se precisar, o arquivo antigo está em `library.v1.bak.json`.
- O histórico ("Tocou recentemente") não faz parte da biblioteca.

## Testes

- Casos compartilhados: `tests/biblioteca/casos/*.json` (junção) e `tests/biblioteca/migracao/*.json`.
  Gerados por `node tests/biblioteca/gerar-casos.js`.
- PC: `dotnet test` em `tests/Onda.Tests`.
- Android: `gradlew :app:testDebugUnitTest` em `android/`.
