// Gera os casos de teste da junção de bibliotecas (tests/biblioteca/casos/*.json).
// Os mesmos casos são usados pelos testes do PC (C#) e do Android (Kotlin).
// Uso: node tests/biblioteca/gerar-casos.js
const fs = require('fs');
const path = require('path');

const T1 = '2026-01-01T00:00:01Z', T2 = '2026-01-01T00:00:02Z', T3 = '2026-01-01T00:00:03Z';
const tr = (id, title) => ({ id, title, channel: 'Canal', duration: 100 });
const it = (id, title, addedAt, updatedAt, deviceId) => ({ track: tr(id, title), addedAt, updatedAt, deviceId });
const tb = (id, deletedAt, deviceId) => ({ id, deletedAt, deviceId });
const pl = (id, name, createdAt, updatedAt, deviceId, items = [], tombstones = []) =>
  ({ id, name, createdAt, updatedAt, deviceId, items, tombstones });
const doc = (deviceId, items = [], tombstones = [], playlists = [], playlistTombstones = []) =>
  ({ format: 'onda-library', schemaVersion: 2, deviceId, favorites: { items, tombstones }, playlists, playlistTombstones });

const casos = {
  '01-uniao-simples': ['Favoritos diferentes nos dois lados: o resultado tem os dois',
    doc('pc-a', [it('a', 'A', T1, T1, 'pc-a')]),
    doc('android-b', [it('b', 'B', T2, T2, 'android-b')]),
    doc('pc-a', [it('a', 'A', T1, T1, 'pc-a'), it('b', 'B', T2, T2, 'android-b')])],
  '02-item-mais-novo-vence': ['Mesmo favorito nos dois lados: vence a alteração mais recente',
    doc('pc-a', [it('a', 'Antigo', T1, T1, 'pc-a')]),
    doc('android-b', [it('a', 'Novo', T1, T2, 'android-b')]),
    doc('pc-a', [it('a', 'Novo', T1, T2, 'android-b')])],
  '03-empate-desempata-por-aparelho': ['Mesma data: vence o deviceId maior, para o resultado ser igual nos dois aparelhos',
    doc('pc-a', [it('a', 'DoPC', T1, T2, 'pc-a')]),
    doc('android-b', [it('a', 'DoCelular', T1, T2, 'android-b')]),
    doc('pc-a', [it('a', 'DoPC', T1, T2, 'pc-a')])],
  '04-tombstone-mais-novo-remove': ['Apagado no outro aparelho depois de adicionado: não volta',
    doc('pc-a', [it('a', 'A', T1, T1, 'pc-a')]),
    doc('android-b', [], [tb('a', T2, 'android-b')]),
    doc('pc-a', [], [tb('a', T2, 'android-b')])],
  '05-readicionado-depois-de-apagar': ['Adicionado de novo depois de apagado: fica, e o tombstone sai',
    doc('pc-a', [], [tb('a', T2, 'pc-a')]),
    doc('android-b', [it('a', 'A', T3, T3, 'android-b')]),
    doc('pc-a', [it('a', 'A', T3, T3, 'android-b')])],
  '06-empate-item-e-tombstone': ['Item e tombstone com a mesma data: o item fica (não perder dados)',
    doc('pc-a', [it('a', 'A', T2, T2, 'pc-a')]),
    doc('android-b', [], [tb('a', T2, 'android-b')]),
    doc('pc-a', [it('a', 'A', T2, T2, 'pc-a')])],
  '07-tombstones-guardam-o-mais-novo': ['O mesmo item apagado nos dois lados: fica o tombstone mais recente',
    doc('pc-a', [], [tb('a', T1, 'pc-a')]),
    doc('android-b', [], [tb('a', T3, 'android-b')]),
    doc('pc-a', [], [tb('a', T3, 'android-b')])],
  '08-playlist-apagada': ['Playlist apagada no outro aparelho depois da última alteração: some',
    doc('pc-a', [], [], [pl('p1', 'Treino', T1, T1, 'pc-a', [it('a', 'A', T1, T1, 'pc-a')])]),
    doc('android-b', [], [], [], [tb('p1', T2, 'android-b')]),
    doc('pc-a', [], [], [], [tb('p1', T2, 'android-b')])],
  '09-playlist-alterada-depois-de-apagada': ['Faixa adicionada depois da exclusão da playlist: a playlist volta',
    doc('pc-a', [], [], [], [tb('p1', T2, 'pc-a')]),
    doc('android-b', [], [], [pl('p1', 'Treino', T1, T1, 'android-b', [it('a', 'A', T1, T1, 'android-b'), it('b', 'B', T3, T3, 'android-b')])]),
    doc('pc-a', [], [], [pl('p1', 'Treino', T1, T1, 'android-b', [it('a', 'A', T1, T1, 'android-b'), it('b', 'B', T3, T3, 'android-b')])])],
  '10-playlist-renomeada-e-faixas-unidas': ['Nome da alteração mais recente; faixas dos dois lados',
    doc('pc-a', [], [], [pl('p1', 'Antigo', T1, T1, 'pc-a', [it('a', 'A', T1, T1, 'pc-a')])]),
    doc('android-b', [], [], [pl('p1', 'Novo', T1, T2, 'android-b', [it('b', 'B', T2, T2, 'android-b')])]),
    doc('pc-a', [], [], [pl('p1', 'Novo', T1, T2, 'android-b', [it('a', 'A', T1, T1, 'pc-a'), it('b', 'B', T2, T2, 'android-b')])])],
  '11-mesmo-nome-ids-diferentes': ['Duas playlists Rock com IDs diferentes: as duas ficam',
    doc('pc-a', [], [], [pl('p1', 'Rock', T1, T1, 'pc-a')]),
    doc('android-b', [], [], [pl('p2', 'Rock', T2, T2, 'android-b')]),
    doc('pc-a', [], [], [pl('p1', 'Rock', T1, T1, 'pc-a'), pl('p2', 'Rock', T2, T2, 'android-b')])],
  '12-faixa-removida-da-playlist': ['Faixa removida da playlist no outro aparelho: sai também aqui',
    doc('pc-a', [], [], [pl('p1', 'Treino', T1, T1, 'pc-a', [it('a', 'A', T1, T1, 'pc-a'), it('b', 'B', T1, T1, 'pc-a')])]),
    doc('android-b', [], [], [pl('p1', 'Treino', T1, T1, 'android-b', [it('a', 'A', T1, T1, 'android-b')], [tb('b', T3, 'android-b')])]),
    doc('pc-a', [], [], [pl('p1', 'Treino', T1, T1, 'pc-a', [it('a', 'A', T1, T1, 'pc-a')], [tb('b', T3, 'android-b')])])],
  '13-importar-vazio-nao-apaga': ['Importar uma biblioteca vazia não apaga nada',
    doc('pc-a', [it('a', 'A', T1, T1, 'pc-a')], [], [pl('p1', 'Treino', T1, T1, 'pc-a', [it('b', 'B', T1, T1, 'pc-a')])]),
    doc('android-b'),
    doc('pc-a', [it('a', 'A', T1, T1, 'pc-a')], [], [pl('p1', 'Treino', T1, T1, 'pc-a', [it('b', 'B', T1, T1, 'pc-a')])])],
  '14-playlist-tombstone-antigo-perde': ['Playlist apagada antes da última alteração do outro lado: fica, tombstone sai',
    doc('pc-a', [], [], [pl('p1', 'Treino', T1, T3, 'pc-a')]),
    doc('android-b', [], [], [], [tb('p1', T2, 'android-b')]),
    doc('pc-a', [], [], [pl('p1', 'Treino', T1, T3, 'pc-a')])],
  '15-faixa-removida-conta-como-alteracao': ['Remover faixa depois da exclusão da playlist também a mantém viva',
    doc('pc-a', [], [], [], [tb('p1', T2, 'pc-a')]),
    doc('android-b', [], [], [pl('p1', 'Treino', T1, T1, 'android-b', [it('a', 'A', T1, T1, 'android-b')], [tb('b', T3, 'android-b')])]),
    doc('pc-a', [], [], [pl('p1', 'Treino', T1, T1, 'android-b', [it('a', 'A', T1, T1, 'android-b')], [tb('b', T3, 'android-b')])])],
};

const dir = path.join(__dirname, 'casos');
fs.mkdirSync(dir, { recursive: true });
for (const [nome, [descricao, local, importado, esperado]] of Object.entries(casos))
  fs.writeFileSync(path.join(dir, nome + '.json'), JSON.stringify({ descricao, local, importado, esperado }, null, 2) + '\n');
console.log(Object.keys(casos).length + ' casos gerados em ' + dir);

// ---------------------------------------------------------------- migração do formato antigo (v1)
// Regra: com "agora" = N ms, favorito na posição i (0 = primeiro do arquivo, o mais novo) recebe N - i;
// playlist j de m recebe N - (m - j); faixa k de n numa playlist recebe N - (n - k).
// Assim a ordem atual das listas é mantida. Faixa repetida na mesma lista fica só uma vez.
const AGORA = '2026-01-01T00:00:10Z';
const ms = (deltaMs) => new Date(Date.parse(AGORA) - deltaMs).toISOString().replace('.000Z', 'Z');
const dev = 'pc-a';
const esperadoMigrado = doc(dev,
  [it('f1', 'F1', ms(0), ms(0), dev), it('f2', 'F2', ms(1), ms(1), dev)], [],
  [pl('p1', 'Rock', ms(2), ms(2), dev, [it('a', 'A', ms(2), ms(2), dev), it('b', 'B', ms(1), ms(1), dev)]),
   pl('p2', 'Vazia', ms(1), ms(1), dev)]);
const t1 = (id, title) => ({ Id: id, Title: title, Channel: 'Canal', Duration: 100 });
const migracoes = {
  'pc-v1': { Version: 1, Favorites: [t1('f1', 'F1'), t1('f2', 'F2'), t1('f1', 'F1')],
    Playlists: [{ Id: 'p1', Name: 'Rock', Tracks: [t1('a', 'A'), t1('b', 'B')] }, { Id: 'p2', Name: 'Vazia', Tracks: [] }] },
  'android-v1': { favorites: [tr('f1', 'F1'), tr('f2', 'F2')],
    playlists: [{ id: 'p1', name: 'Rock', tracks: [tr('a', 'A'), tr('b', 'B'), tr('a', 'A')] }, { id: 'p2', name: 'Vazia', tracks: [] }] },
};
const dirMig = path.join(__dirname, 'migracao');
fs.mkdirSync(dirMig, { recursive: true });
for (const [nome, antigo] of Object.entries(migracoes))
  fs.writeFileSync(path.join(dirMig, nome + '.json'),
    JSON.stringify({ descricao: 'Migração do formato antigo: ' + nome, agora: AGORA, deviceId: dev, antigo, esperado: esperadoMigrado }, null, 2) + '\n');
console.log(Object.keys(migracoes).length + ' casos de migração gerados em ' + dirMig);

// ---------------------------------------------------------------- histórico de reproduções (Fase 6)
// Junção: união por (faixa, data, aparelho). Consultas: "Tocou recentemente", "Sua semana" e "Redescubra".
const play = (trackId, playedAt, deviceId) => ({ trackId, playedAt, deviceId });
const hist = (tracks, plays) => ({ tracks, plays });
const comHist = (d, h) => Object.assign({}, d, { history: h });

const casosHist = {
  '16-historico-uniao': ['Histórico: reproduções dos dois lados se somam; a mesma reprodução não duplica',
    comHist(doc('pc-a'), hist([tr('a', 'A')], [play('a', T1, 'pc-a')])),
    comHist(doc('android-b'), hist([tr('a', 'A'), tr('b', 'B')], [play('a', T1, 'pc-a'), play('b', T2, 'android-b'), play('a', T3, 'android-b')])),
    comHist(doc('pc-a'), hist([tr('a', 'A'), tr('b', 'B')], [play('a', T1, 'pc-a'), play('b', T2, 'android-b'), play('a', T3, 'android-b')]))],
  '17-historico-so-de-um-lado': ['Histórico só no arquivo importado: entra inteiro',
    doc('pc-a', [it('f', 'F', T1, T1, 'pc-a')]),
    comHist(doc('android-b'), hist([tr('b', 'B')], [play('b', T2, 'android-b')])),
    comHist(doc('pc-a', [it('f', 'F', T1, T1, 'pc-a')]), hist([tr('b', 'B')], [play('b', T2, 'android-b')]))],
};
for (const [nome, [descricao, local, importado, esperado]] of Object.entries(casosHist))
  fs.writeFileSync(path.join(dir, nome + '.json'), JSON.stringify({ descricao, local, importado, esperado }, null, 2) + '\n');
console.log(Object.keys(casosHist).length + ' casos de histórico gerados em ' + dir);

const dirHist = path.join(__dirname, 'historico');
fs.mkdirSync(dirHist, { recursive: true });
const AGORA_H = '2026-03-01T12:00:00Z';
const atras = (dias, seg = 0) => new Date(Date.parse(AGORA_H) - dias * 86400000 - seg * 1000).toISOString().replace('.000Z', 'Z');
const consultas = {
  descricao: 'Consultas do Início. Sua semana: mais tocadas nos últimos 7 dias (empate: tocada mais recentemente). ' +
    'Redescubra: favoritas sem tocar há 30 dias (nunca tocada conta desde que virou favorita), da mais esquecida para a menos. ' +
    'Recentes: faixas distintas, da última reprodução para trás.',
  agora: AGORA_H,
  historico: hist(['x', 'y', 'z', 'w', 'f1', 'f3'].map(id => tr(id, id.toUpperCase())), [
    play('x', atras(1), 'pc-a'), play('x', atras(2), 'pc-a'), play('x', atras(3), 'android-b'),
    play('y', atras(0, 3600), 'pc-a'), play('y', atras(5), 'pc-a'),
    play('z', atras(6), 'pc-a'), play('z', atras(6, 1), 'pc-a'),
    play('w', atras(10), 'pc-a'),
    play('f1', atras(40), 'pc-a'),
    play('f3', atras(2, 60), 'pc-a'),
  ]),
  favoritos: [it('f1', 'F1', atras(90), atras(90), 'pc-a'), it('f2', 'F2', atras(60), atras(60), 'pc-a'),
              it('f3', 'F3', atras(90), atras(90), 'pc-a'), it('f4', 'F4', atras(5), atras(5), 'pc-a')],
  recentes: ['y', 'x', 'f3', 'z', 'w', 'f1'],
  semana: ['x', 'y', 'z', 'f3'],
  redescubra: ['f2', 'f1'],
};
fs.writeFileSync(path.join(dirHist, 'consultas.json'), JSON.stringify(consultas, null, 2) + '\n');

// Arquivo antigo do histórico (só as últimas faixas, sem datas): cada faixa vira uma reprodução "agora",
// escalonada por milissegundo para manter a ordem (a primeira do arquivo é a mais recente).
const msH = (d) => new Date(Date.parse(AGORA) - d).toISOString().replace('.000Z', 'Z');
const esperadoHist = hist([tr('r1', 'R1'), tr('r2', 'R2')], [play('r1', msH(0), dev), play('r2', msH(1), dev)]);
const migHist = {
  'historico-pc-v1': { Version: 1, Recent: [t1('r1', 'R1'), t1('r2', 'R2'), t1('r1', 'R1')] },
  'historico-android-v1': [tr('r1', 'R1'), tr('r2', 'R2')],
};
for (const [nome, antigo] of Object.entries(migHist))
  fs.writeFileSync(path.join(dirHist, nome + '.json'),
    JSON.stringify({ descricao: 'Migração do histórico antigo: ' + nome, agora: AGORA, deviceId: dev, antigo, esperado: esperadoHist }, null, 2) + '\n');
console.log('consultas e ' + Object.keys(migHist).length + ' migrações de histórico gerados em ' + dirHist);
