// Gera tests/sincronizacao/vetor.json: valores fixos de criptografia da sincronização pela rede.
// O PC (tests/Onda.Tests) e o Android (LibrarySyncTest) precisam chegar exatamente aos mesmos bytes.
// Rodar com: node tests/sincronizacao/gerar-vetor.js
const crypto = require("crypto");
const fs = require("fs");
const path = require("path");

const pin = "042917";
const salt = Buffer.from("00112233445566778899aabbccddeeff", "hex");
const nonce = Buffer.from("0102030405060708090a0b0c", "hex");
const discoveryNonce = Buffer.from("f0e1d2c3b4a5968778695a4b3c2d1e0f", "hex");
const aad = "onda-sync/1 envio";
const plaintext = '{"format":"onda-library","teste":"ação"}';

const key = crypto.pbkdf2Sync(Buffer.from(pin, "utf8"), salt, 100000, 32, "sha256");
const c = crypto.createCipheriv("aes-256-gcm", key, nonce, { authTagLength: 16 });
c.setAAD(Buffer.from(aad, "utf8"));
const sealed = Buffer.concat([nonce, c.update(Buffer.from(plaintext, "utf8")), c.final(), c.getAuthTag()]);

const tag = (label) => crypto.createHmac("sha256", Buffer.from("onda-sync-descoberta:" + pin, "utf8"))
  .update(Buffer.concat([Buffer.from(label, "utf8"), discoveryNonce])).digest().subarray(0, 16);

const out = {
  descricao: "Vetor fixo da sincronização: chave PBKDF2-SHA256 (100000 iterações), AES-256-GCM e assinaturas da busca na rede",
  pin, salt: salt.toString("hex"), nonce: nonce.toString("hex"), aad, plaintext,
  key: key.toString("hex"),
  sealed: sealed.toString("hex"),
  discoveryNonce: discoveryNonce.toString("hex"),
  tagQuem: tag("quem").toString("hex"),
  tagAqui: tag("aqui").toString("hex"),
};
fs.writeFileSync(path.join(__dirname, "vetor.json"), JSON.stringify(out, null, 2) + "\n");
console.log("vetor.json gerado");
