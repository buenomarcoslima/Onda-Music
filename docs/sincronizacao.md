# Sincronização da biblioteca pela rede (Wi-Fi com PIN)

Junta a biblioteca de dois aparelhos na mesma rede local, sem nuvem e sem conta.
O resultado é o mesmo de exportar num aparelho e importar no outro, nos dois sentidos, numa operação só.
Vão favoritos, playlists e o histórico de reproduções
(regras da junção em [formato-biblioteca.md](formato-biblioteca.md)).

- **PC e celular/tablet:** podem **Receber** e **Enviar**.
- **TV:** só **Receber** (mostra o PIN; não é preciso digitar nada com o controle remoto).

Onde fica: **Configurações → Sincronizar pela rede** (PC) e **Ajustes → Sincronizar pela rede** (Android).

## Como usar

1. No aparelho A, escolha **Receber**. Aparece um PIN de 6 dígitos.
2. No aparelho B, escolha **Enviar** e digite o PIN.
3. B procura A na rede por até ~5 s. Se não achar, aparece o campo **Endereço do outro aparelho**:
   digite o endereço mostrado na tela Receber (ex.: `192.168.0.12`) e tente de novo.
4. Os dois aparelhos ficam com a biblioteca juntada e mostram o resumo do que mudou.

## Segurança

- **PIN novo a cada vez**, sorteado com gerador criptográfico.
- **O PIN expira em 2 minutos.** Depois disso, a tela mostra outro.
- **Servidor só ligado enquanto a tela Receber está aberta.** Fechar a tela desliga tudo, inclusive uma troca em andamento.
  Depois de uma troca bem-sucedida, o servidor também desliga.
- **Três tentativas com PIN errado** (na busca ou na conexão) fecham o servidor e geram PIN novo.
- **Dados cifrados com o PIN:** a cada PIN o receptor sorteia um "sal" de 16 bytes; a chave é
  PBKDF2-HMAC-SHA256(PIN, sal, 100.000 iterações, 32 bytes) e os dados vão em **AES-256-GCM**,
  que também detecta qualquer alteração no caminho. PIN errado = a mensagem não abre.
- O PIN nunca é enviado pela rede. A busca leva só uma assinatura HMAC feita com ele.

### Limitações (leia)

- **PIN de 6 dígitos é fraco contra quem grava o tráfego.** São só 1 milhão de PINs possíveis.
  Alguém na mesma rede que capture os pacotes de uma sincronização consegue testar todos no próprio computador
  (em segundos ou minutos) e então ler a biblioteca trocada. O limite de 3 tentativas e 2 minutos protege
  só contra quem tenta adivinhar **ao vivo**. Prefira redes de casa; evite redes públicas.
- O conteúdo trocado é só a biblioteca: favoritos, playlists e histórico de reproduções (IDs, títulos, canais, durações e
  quando cada faixa foi ouvida). Nada de senhas.
- Quem está na rede pode ver que há um Onda esperando a sincronização (as portas ficam abertas enquanto a tela Receber está aberta)
  e pode, com 3 tentativas erradas, forçar a troca do PIN.
- O relógio de cada aparelho decide qual alteração é mais nova (como na importação).

## Redes onde não funciona

- **Rede de visitantes** e redes com **isolamento de clientes** (muito comum em hotéis, escolas, empresas e em
  alguns roteadores de operadora): os aparelhos não se enxergam. Nem o endereço manual resolve.
- **Aparelhos em redes diferentes:** por exemplo, um no Wi-Fi de 5 GHz "visitante" e outro no principal,
  ou o celular nos dados móveis.
- **VPN ligada** em um dos aparelhos pode desviar o tráfego da rede local.
- Algumas redes descartam os avisos em broadcast: a busca falha, mas o **endereço manual** costuma funcionar.

## Firewall do Windows

Ao escolher **Receber** no PC pela primeira vez, o Windows pode perguntar se permite o Onda na rede.
Permita em **redes privadas**. Se a rede estiver marcada como **pública**, o Windows bloqueia por padrão:
marque a rede como privada (Configurações → Rede e Internet → propriedades da rede) ou libere o Onda no firewall.
Para **Enviar** do PC não é preciso liberar nada.

Antivírus com firewall próprio podem bloquear da mesma forma.

## Protocolo (versão 1)

Implementações: `windows/Core/LibrarySync.cs` e `android/app/src/main/java/com/onda/player/LibrarySync.kt`.

| Item | Valor |
|---|---|
| Busca | UDP, porta **47321** |
| Troca | TCP, porta **47322** (fixa, para o endereço manual) |
| Chave da busca | `HMAC-SHA256(chave = "onda-sync-descoberta:" + PIN)` |
| Chave da troca | `PBKDF2-HMAC-SHA256(PIN em UTF-8, sal, 100000, 32 bytes)` |
| Cifra | AES-256-GCM, nonce de 12 bytes, etiqueta de 16 bytes |

**Busca.** O emissor manda, por todas as placas de rede (broadcast da sub-rede e `255.255.255.255`), uma vez por segundo:

```
ONDA-SYNC/1 QUEM <nonce: 16 bytes em hex> <HMAC("quem" + nonce), primeiros 16 bytes, hex>
```

O receptor, se a assinatura confere, responde direto ao emissor:

```
ONDA-SYNC/1 AQUI <porta TCP> <mesmo nonce> <HMAC("aqui" + nonce), 16 bytes, hex> <nome do aparelho>
```

Assinatura errada conta uma tentativa (uma vez por nonce; o emissor repete o mesmo nonce durante a busca).

**Troca.** O emissor conecta por TCP:

1. Receptor → emissor: linha de texto `ONDA-SYNC/1 <sal: 16 bytes em hex>\n`.
2. Emissor → receptor: quadro com `AES-GCM(chave, AAD = "onda-sync/1 envio", biblioteca do emissor)`.
3. Receptor: se não abrir, responde um quadro vazio (= PIN errado, conta uma tentativa) e fecha.
   Se abrir, junta com a sua biblioteca, grava e responde
   `AES-GCM(chave, AAD = "onda-sync/1 resposta", biblioteca juntada)`.
4. Emissor junta a resposta com a sua biblioteca e grava.

Quadro: 4 bytes com o tamanho (inteiro big-endian) + dados. Dados cifrados: `nonce (12) + texto cifrado + etiqueta (16)`.
Tamanho máximo de um quadro: 32 MB. A biblioteca vai no formato 2, em UTF-8.

## Testes

- Vetor fixo em `tests/sincronizacao/vetor.json` (gerado por `node tests/sincronizacao/gerar-vetor.js`):
  o PC e o Android precisam chegar aos mesmos bytes.
- PC (`tests/Onda.Tests/LibrarySyncTests.cs`) e Android (`LibrarySyncTest.kt`): busca e troca de verdade pela rede local
  da própria máquina (127.0.0.1), PIN errado 3 vezes na busca e na troca, expiração do PIN, fechar a tela,
  endereço que não é um Onda, e as duas bibliotecas iguais no fim.
