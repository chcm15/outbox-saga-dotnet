# ADR 0002: inbox no consumidor para efeito exatamente uma vez

## Contexto

O RabbitMQ e o relay da outbox entregam pelo menos uma vez. A mesma mensagem pode chegar duas vezes, por reentrega depois de queda ou por republicação do relay. Reservar estoque ou cobrar duas vezes é inaceitável.

## Decisão

Cada consumidor grava `(mensagem_id, consumidor)` numa tabela `inbox` na mesma transação em que aplica o efeito. A chave primária barra a segunda gravação: a mensagem repetida é reconhecida e descartada. O ack para o broker só sai depois do commit. Além disso, os participantes são idempotentes pelo pedido: uma segunda reserva ou cobrança do mesmo pedido devolve a decisão já gravada.

## Consequências

- Entrega pelo menos uma vez mais inbox dá efeito exatamente uma vez no banco.
- A inbox também cresce e precisa de limpeza por idade, maior que a janela máxima de reentrega.
- Falha de processamento vai para a fila de mensagens mortas (DLQ) em vez de voltar e girar sem fim.
