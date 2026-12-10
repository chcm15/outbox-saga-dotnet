# ADR 0003: saga orquestrada, escrita como função pura

## Contexto

O pedido envolve dois participantes: estoque e pagamento. Não há transação distribuída entre eles. Se o pagamento for recusado depois da reserva, a reserva precisa ser desfeita por uma ação de compensação.

## Decisão

Um orquestrador central conduz a saga. A lógica é uma função pura em `OutboxSaga.Core`: recebe o estado e a resposta, devolve o novo estado e os comandos. A infraestrutura só carrega o estado com trava de linha, aplica a função e grava o resultado junto com os comandos na outbox. O pedido é a própria instância da saga.

Escolhi orquestração em vez de coreografia porque o fluxo inteiro fica legível num só arquivo e o estado do pedido tem um dono claro.

## Consequências

- Toda a regra da saga é testada sem banco nem fila, incluindo respostas fora de ordem e repetidas, que não mudam nada.
- O orquestrador é um ponto de acoplamento: cada participante novo exige mudar a saga.
- Falta prazo: se um participante nunca responder, o pedido fica esperando. O próximo passo é um temporizador que dispare a compensação.
