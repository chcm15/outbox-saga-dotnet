# ADR 0001: outbox transacional em vez de publicar direto no broker

## Contexto

Ao criar um pedido, o sistema precisa gravar no banco e avisar o estoque pelo RabbitMQ. Gravar e publicar são duas operações em sistemas diferentes. Se a gravação der certo e a publicação falhar, o pedido fica parado para sempre. Se a publicação sair e a transação for desfeita, o estoque reserva itens de um pedido que não existe.

## Decisão

A mudança de estado e as mensagens de saída são gravadas na mesma transação do PostgreSQL, numa tabela `outbox`. Um relay separado lê as linhas pendentes, publica com confirmação do broker (publisher confirms) e só então marca `publicado_em`. As linhas são lidas com `FOR UPDATE SKIP LOCKED`, então mais de uma instância do relay pode rodar.

## Consequências

- Não existe mensagem sem estado gravado nem estado gravado sem mensagem.
- A entrega passa a ser pelo menos uma vez: se o relay cair entre publicar e marcar, a linha sai de novo. Quem consome precisa ser idempotente (ADR 0002).
- Há atraso de até um intervalo de varredura (200 ms aqui). Para latência menor, o próximo passo seria `LISTEN/NOTIFY` ou captura de mudanças (CDC).
- A tabela cresce. Falta uma rotina que apague linhas publicadas antigas.
