# Cabe no Bolso

App para comparar produtos e planejar o pagamento. O `index.html` da raiz continua sendo o app de hoje, inclusive no GitHub Pages. A pasta `server/` serve esse mesmo app só para quem comprou: a pessoa entra com o email da compra no Mercado Pago e uma senha.

## Rodar

Na pasta `server`:

```bash
dotnet run
```

Abra [http://127.0.0.1:5080](http://127.0.0.1:5080).

O perfil de desenvolvimento já define `DEV_FAKE_PURCHASES=teste@exemplo.com`. Esse email entra sem Mercado Pago. Fora de Development a variável é ignorada.

| Email | O que acontece |
| --- | --- |
| `teste@exemplo.com` | Compra de teste. Crie uma senha e use o app. |
| `naocomprou@exemplo.com` | Não comprou. A tela explica e mostra "Comprar acesso". |

1. Abra o app: a tela **Entrar**.
2. **Primeiro acesso? Crie sua senha**: digite o email e a senha duas vezes.
3. Se o email comprou, você entra direto no app. **Sair** fica no topo.
4. Na próxima vez, entre com email e senha.

O banco fica em `data/app.db`, na raiz do repositório, e não entra no git.

## Testes

```bash
dotnet test server/tests/CabeNoBolso.Server.Tests.csproj
```

## Variáveis de ambiente

| Variável | Função |
| --- | --- |
| `MP_ACCESS_TOKEN` | Token para consultar o pagamento na API do Mercado Pago. |
| `MP_WEBHOOK_SECRET` | Segredo que valida o cabeçalho `x-signature`. |
| `COMPRAR_URL` | Link do Checkout Pro usado em "Comprar acesso". |
| `DEV_FAKE_PURCHASES` | Lista de emails liberados sem pagamento. Só vale com `ASPNETCORE_ENVIRONMENT=Development`. |
| `DATABASE_PATH` | Caminho do SQLite. Se vazio, usa `data/app.db`. |

Não coloque token real no git. O modelo vazio está em `server/appsettings.Example.json`. Publicar no VPS está em `docs/deploy.md`.

## O que este protótipo não faz

- Recuperar senha por email. A tela diz: "Esqueceu a senha? Fale com o suporte."
- Painel administrativo.
- Mudar as contas, a comparação ou o histórico do app de hoje.
- Publicar de verdade. O GitHub Pages segue servindo o `index.html` aberto até alguém apontar o domínio para este servidor.
