# outbox-saga-dotnet

Outbox transacional, inbox idempotente e saga de pedido com compensação, em .NET 10 com PostgreSQL e RabbitMQ.

Projeto de estudo pessoal, com dados sintéticos.

## Problema

Um pedido precisa reservar estoque e cobrar o pagamento, cada um num serviço diferente, sem transação distribuída. Dois erros clássicos aparecem: gravar no banco e publicar no broker em passos separados (um dos dois falha e o sistema fica inconsistente) e processar a mesma mensagem duas vezes (o broker entrega pelo menos uma vez). E quando o pagamento é recusado depois da reserva, alguém precisa desfazer a reserva.

Este projeto resolve os três com padrões conhecidos: outbox na mesma transação da mudança de estado, inbox no consumidor e saga orquestrada com compensação.

## Arquitetura

```mermaid
flowchart LR
    api["API<br/>POST /pedidos"] -->|"pedido e comando<br/>na mesma transação"| db[("PostgreSQL<br/>pedidos, outbox, inbox<br/>estoque, pagamentos")]
    relay["Relay da outbox<br/>SKIP LOCKED e publisher confirms"] -->|"lê pendentes"| db
    relay -->|"publica"| mq{{"RabbitMQ<br/>filas duráveis com DLQ"}}
    mq -->|"estoque.comandos"| est["Estoque<br/>reserva tudo ou nada"]
    mq -->|"pagamento.comandos"| pag["Pagamento simulado"]
    mq -->|"saga.respostas"| saga["Orquestrador<br/>PedidoSaga"]
    est & pag & saga -->|"inbox, efeito e respostas<br/>na mesma transação"| db
```

Fluxo da saga:

```mermaid
stateDiagram-v2
    state "Aguardando estoque" as AE
    state "Aguardando pagamento" as AP
    state "Compensando" as C
    state "Confirmado" as OK
    state "Cancelado" as X
    [*] --> AE: pedido criado, ReservarEstoque
    AE --> AP: EstoqueReservado, CobrarPagamento
    AE --> X: EstoqueIndisponivel
    AP --> OK: PagamentoAprovado
    AP --> C: PagamentoRecusado, LiberarEstoque
    C --> X: EstoqueLiberado
    OK --> [*]
    X --> [*]
```

Projetos:

| Projeto | Papel |
|---|---|
| `OutboxSaga.Core` | Mensagens, roteamento e a saga como função pura. Sem dependências |
| `OutboxSaga.Infrastructure` | Npgsql e RabbitMQ.Client: outbox, relay, inbox, consumidores e os três participantes |
| `OutboxSaga.Api` | Minimal API que cria e consulta pedidos e liga relay e consumidores no mesmo processo |

## Como rodar

Precisa de Docker.

```bash
docker compose up --build
```

Sobe PostgreSQL, RabbitMQ (painel em `http://localhost:15672`) e a API em `http://localhost:8080`, com estoque fictício de `CANECA-300`, `CAMISETA-M` e `CADERNO-A5`. As senhas são valores óbvios de desenvolvimento, definidos só no `docker-compose.yml`; para trocar, copie `.env.example` para `.env`.

```bash
curl -i -X POST localhost:8080/pedidos -H "Content-Type: application/json" \
  -d '{"cliente":"cliente-001","itens":[{"sku":"CANECA-300","quantidade":2,"precoCentavos":4590}]}'
curl localhost:8080/pedidos/{id}
```

A criação responde 202 e o pedido passa a `Confirmado` em instantes. Um total acima de R$ 5.000,00 é recusado pelo pagamento simulado e termina `Cancelado` depois da compensação. Pedir mais do que o saldo termina `Cancelado` sem cobrança.

Para rodar a API fora do Docker, suba só a infraestrutura com `docker compose up -d postgres rabbitmq` e defina `ConnectionStrings__Pedidos` e `ConnectionStrings__Rabbit` apontando para `localhost` com as senhas do compose.

## Decisões

- [ADR 0001: outbox transacional](docs/adr/0001-outbox-transacional.md). Porque gravar e publicar em passos separados deixa o sistema inconsistente quando um dos dois falha.
- [ADR 0002: inbox para idempotência](docs/adr/0002-inbox-para-idempotencia.md). Porque o broker entrega pelo menos uma vez e reservar ou cobrar duas vezes não é aceitável.
- [ADR 0003: saga orquestrada como função pura](docs/adr/0003-saga-orquestrada-como-funcao-pura.md). Porque o fluxo fica legível num lugar só e toda a regra é testável sem infraestrutura.
- SQL direto com Npgsql, sem ORM. Porque o ponto do estudo são as transações, as travas e o `SKIP LOCKED`, que ficam explícitos no código.
- Ack só depois do commit, e erro vai para a DLQ. Porque ack antes do commit perde mensagem, e devolver para a fila faz uma mensagem venenosa girar sem fim.
- Reserva ordenada por SKU dentro de um savepoint. Porque a ordem fixa evita deadlock e o savepoint desfaz a baixa parcial sem perder a resposta.

## Testes

```bash
dotnet test
```

| Projeto | O que cobre |
|---|---|
| `OutboxSaga.Core.Tests` | Todas as transições da saga, respostas fora de ordem e repetidas, roteamento, serialização e validação do pedido |
| `OutboxSaga.Integration.Tests` | PostgreSQL e RabbitMQ reais com Testcontainers: atomicidade da outbox, relay com confirmação, mensagem sem rota, entrega repetida, reserva tudo ou nada e a saga de ponta a ponta (confirmação, compensação, falta de estoque e oito pedidos disputando cinco unidades) |

Sem Docker, os testes de integração aparecem como pulados, com o motivo. No CI a variável `SAGA_REQUIRE_DOCKER=true` faz esses testes falharem em vez de pular. Os testes usam xUnit v3 no Microsoft Testing Platform. O CI compila, roda todos os testes, constrói a imagem Docker sem publicar e faz varredura de segredos com gitleaks.

## Limitações e próximos passos

- Saga sem prazo: se um participante não responder, o pedido espera para sempre. Próximo passo: temporizador que dispare a compensação.
- Outbox e inbox crescem sem limpeza. Falta uma rotina por idade.
- O relay varre a tabela a cada 200 ms. `LISTEN/NOTIFY` ou CDC reduziriam a latência.
- Uma falha passageira já manda a mensagem para a DLQ. Falta nova tentativa com espera antes disso.
- Estoque, pagamento e orquestrador rodam no mesmo processo e no mesmo banco por simplicidade. Em produção, cada serviço teria o próprio banco, a própria outbox e a própria inbox.
- Sem autenticação e sem observabilidade distribuída (o `CorrelationId` da mensagem já carrega o id do pedido, pronto para tracing).

## Licença

[MIT](LICENSE).
