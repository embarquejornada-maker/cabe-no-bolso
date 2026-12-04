# Publicar o Cabe no Bolso no VPS

O servidor é uma minimal API em .NET 8. Ele escuta só em `127.0.0.1`. O Caddy já instalado no VPS termina o HTTPS e encaminha um domínio. Os outros sites continuam nos blocos que já existem: acrescente um bloco novo e não edite o restante.

Nada neste guia usa token, senha ou domínio reais. Troque `EXEMPLO.projetosdalu.com.br` pelo domínio da dona.

## 1. Publicar os arquivos

Na sua máquina, a partir da raiz do repositório:

```bash
dotnet publish server/CabeNoBolso.Server.csproj -c Release -o /tmp/cabe-no-bolso-publish
```

No VPS, o app fica em `/opt/cabe-no-bolso` e o banco em `/var/lib/cabe-no-bolso`. O banco fica fora da pasta publicada para um publish novo não apagar as compras.

```bash
sudo useradd --system --home /var/lib/cabe-no-bolso --shell /usr/sbin/nologin cabenobolso || true
sudo mkdir -p /opt/cabe-no-bolso /var/lib/cabe-no-bolso
sudo rsync -a --delete /tmp/cabe-no-bolso-publish/ /opt/cabe-no-bolso/
sudo chown -R cabenobolso:cabenobolso /opt/cabe-no-bolso /var/lib/cabe-no-bolso
```

Confira que `/opt/cabe-no-bolso/index.html` e `/opt/cabe-no-bolso/Pages/login.html` foram junto. O `rsync --delete` só mexe em `/opt/cabe-no-bolso`. O SQLite não está nessa pasta.

## 2. Variáveis

Crie `/etc/cabe-no-bolso.env` com permissão `600` e dono `root`. Valores de exemplo, sem segredo real:

```bash
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_URLS=http://127.0.0.1:5080
DATABASE_PATH=/var/lib/cabe-no-bolso/app.db
MP_ACCESS_TOKEN=
MP_WEBHOOK_SECRET=
COMPRAR_URL=
```

- `MP_ACCESS_TOKEN` é o access token da aplicação no painel do Mercado Pago.
- `MP_WEBHOOK_SECRET` é o segredo de assinatura do webhook.
- `COMPRAR_URL` é o link do Checkout Pro que abre em "Comprar acesso".
- Não defina `DEV_FAKE_PURCHASES` em produção. Se alguém deixar a variável no ambiente, o servidor ignora a lista e registra um aviso. Ela só libera email com `ASPNETCORE_ENVIRONMENT=Development`.

```bash
sudo chown root:root /etc/cabe-no-bolso.env
sudo chmod 600 /etc/cabe-no-bolso.env
```

## 3. systemd

`/etc/systemd/system/cabe-no-bolso.service`:

```ini
[Unit]
Description=Cabe no Bolso
After=network.target

[Service]
User=cabenobolso
Group=cabenobolso
WorkingDirectory=/opt/cabe-no-bolso
ExecStart=/usr/bin/dotnet /opt/cabe-no-bolso/CabeNoBolso.Server.dll
EnvironmentFile=/etc/cabe-no-bolso.env
Restart=on-failure
RestartSec=5
NoNewPrivileges=true

[Install]
WantedBy=multi-user.target
```

A porta `5080` fica só na máquina local, por causa de `ASPNETCORE_URLS`. Não abra essa porta no firewall.

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now cabe-no-bolso
sudo systemctl status cabe-no-bolso
curl -sI http://127.0.0.1:5080/login.html
```

A resposta esperada é `200` na tela de entrar. A raiz sem cookie responde `302` para `/login.html`.

## 4. Caddy

No Caddyfile, deixe os blocos dos outros sites como estão. Acrescente só este:

```caddy
EXEMPLO.projetosdalu.com.br {
	encode gzip
	reverse_proxy 127.0.0.1:5080
}
```

```bash
sudo caddy validate --config /etc/caddy/Caddyfile
sudo systemctl reload caddy
```

O Caddy pede o certificado desse domínio. O cookie de sessão sai com `HttpOnly`, `Secure` e `SameSite=Lax` porque o ambiente é Production. O navegador recebe o cookie pelo HTTPS do Caddy.

## 5. Webhook do Mercado Pago

No painel da aplicação, a URL de notificação é:

```text
https://EXEMPLO.projetosdalu.com.br/api/mercadopago/webhook
```

Evento: pagamentos. O servidor valida `x-signature` com `MP_WEBHOOK_SECRET`, consulta `GET https://api.mercadopago.com/v1/payments/{id}` com `MP_ACCESS_TOKEN` e, se `status` for `approved`, grava o email do pagador. O mesmo `payment_id` não duplica a linha. `refunded` e `charged_back` marcam a compra como inativa e a pessoa deixa de entrar. Estorno parcial em que o status continua `approved` não bloqueia.

Um aviso com assinatura errada responde `401` e não grava nada. Se a API do Mercado Pago falhar, a resposta é `500` para a notificação ser tentada de novo.

## 6. Atualizar depois

```bash
dotnet publish server/CabeNoBolso.Server.csproj -c Release -o /tmp/cabe-no-bolso-publish
sudo rsync -a --delete /tmp/cabe-no-bolso-publish/ /opt/cabe-no-bolso/
sudo chown -R cabenobolso:cabenobolso /opt/cabe-no-bolso
sudo systemctl restart cabe-no-bolso
```

Para copiar o banco, pare o serviço e copie `/var/lib/cabe-no-bolso/app.db`. As chaves do cookie de sessão ficam em `/var/lib/cabe-no-bolso/keys`. Sem essa pasta, um restart desconecta quem estava logado.

## 7. Voltar atrás sem mexer nos outros sites

```bash
sudo systemctl disable --now cabe-no-bolso
```

Remova apenas o bloco `EXEMPLO.projetosdalu.com.br` do Caddyfile e recarregue o Caddy. O `index.html` da raiz do repositório não é alterado por este servidor: o GitHub Pages, se ainda estiver no ar, continua servindo o app aberto.
