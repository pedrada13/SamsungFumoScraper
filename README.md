# SamsungFumoScraper

Ferramenta local em **.NET 8.0** (ASP.NET Core Blazor Interactive Server + CLI) que emula o agente oficial **FotaAgent** (`com.wssyncmldm`) via protocolo **OMA-DM 1.2 / FUMO** da Samsung para consultar e baixar **apenas o pacote OTA delta (`.bin`)** das atualizações mensais do seu próprio aparelho — evitando o download de 8–12 GB do firmware completo para Odin (`BL`, `AP`, `CP`, `CSC`, `HOME_CSC`).

> **Privacidade:** Diferente da versão antiga em WebAssembly, esta versão roda **100% localmente** na sua máquina, sem nenhum proxy CORS de terceiros. Seu IMEI, número de série e requisições são enviados diretamente do seu computador para os servidores oficiais da Samsung.

## Estrutura da solução

- `SamsungFumoClient` — biblioteca .NET 8 (baseada no upstream GPLv3 `timschneeb/SamsungFumoClient`) modernizada com suporte completo aos nós e cabeçalhos do `FotaAgent`, suporte a `int64` para OTAs > 2 GB, ordem canônica `AP/CSC/CP`, `DesCrypt` thread-safe, tratamento do `HTTP 406 / FUD_3062` (SAK) e parser de `version.xml` e Download Descriptor XML.
- `SamsungFumoScraper` — interface web Blazor Interactive Server (.NET 8 + MudBlazor 8) em português (PT-BR) com modos **Smartphone Android**, **Tablet Wi-Fi**, **Galaxy Buds** e **Modo Avançado (FotaAgent)**, além de explorador de `version.xml` e endpoint local de streaming `/api/download-ota/{token}` restrito aos hosts oficiais da Samsung.
- `SamsungFumoCli` — ferramenta de linha de comando para consultar `version.xml`, buscar o link OTA delta e baixar o `.bin` com verificação MD5.
- `SamsungFumoClient.Tests` — testes automatizados xUnit cobrindo criptografia, OAuth, SyncML/WBXML, registro OSP/SAK, Download Descriptor, `version.xml` e fluxo ponta a ponta com mocks.

## Pré-requisitos

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Como executar

### Interface Web (Blazor Server)

```bash
dotnet run --project SamsungFumoScraper
```

Depois abra `http://localhost:5080` no navegador.

### Linha de comando (CLI)

1. Consultar versões públicas e caminhos de delta (`version.xml`):

```bash
dotnet run --project SamsungFumoCli -- versions --model SM-S711B --csc ZTO
```

2. Buscar o link do pacote OTA delta para o seu dispositivo:

```bash
dotnet run --project SamsungFumoCli -- fetch \
  --model SM-S711B \
  --csc ZTO \
  --imei 351234567890123 \
  --serial R5CR1234ABC \
  --firmware S711BXXSJGZI6/S711BOWOJGZI6/S711BXXSJGZI6
```

Adicione `--download` (ou `--download meu_ota.bin --verify-md5`) para baixar diretamente o arquivo `.bin` com o cabeçalho `User-Agent` esperado pela Samsung.

### Testes

```bash
dotnet test SamsungFumoScraper.sln -c Release
```

## Observações sobre o protocolo & SAK (`FUD_3062`)

- **Registro OSP (`HTTP 406 / FUD_3062`):** Em modelos Galaxy mais recentes, a Samsung pode responder `HTTP 406` com `<code>FUD_3062</code>` (*"Requested model has to certify using SAK"*). A ferramenta trata esse retorno como aviso e prossegue automaticamente para a sessão SyncML DM (aparelhos já registrados no servidor ainda podem obter o pacote normalmente). O modo avançado também permite informar certificados `AppCert`, `SakCert` e `RootCert` ou marcar **Pular registro OSP**.
- **OpenSSL 3.0+ (Linux):** Caso seu ambiente encontre erro de renegociação TLS legada ao conectar aos servidores da Samsung, execute com `OPENSSL_CONF=openssl.custom`:

```bash
OPENSSL_CONF=openssl.custom dotnet run --project SamsungFumoScraper
```

- **Expiração dos links:** URLs retornadas por `fota-secure-dn.ospserver.net` contêm parâmetros temporários (`px-time` / `px-hash`). Faça o download logo após a consulta.

## Licença e atribuição

Este projeto é distribuído sob a licença **[GPLv3](LICENSE)**.
Baseado no trabalho original de Tim Schneeberger ([`timschneeb/SamsungFumoScraper`](https://github.com/timschneeb/SamsungFumoScraper) e [`timschneeb/SamsungFumoClient`](https://github.com/timschneeb/SamsungFumoClient)).

Ferramenta destinada exclusivamente ao uso legítimo com os dados do seu próprio dispositivo. Não é afiliada à Samsung.
