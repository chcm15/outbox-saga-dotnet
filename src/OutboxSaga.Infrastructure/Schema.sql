-- Esquema do estudo. Idempotente: pode rodar a cada subida.

create table if not exists pedidos (
    id              uuid primary key,
    cliente         text        not null,
    itens           jsonb       not null,
    total_centavos  bigint      not null,
    status          text        not null,
    motivo          text        null,
    criado_em       timestamptz not null default now(),
    atualizado_em   timestamptz not null default now()
);

-- Outbox: gravada na mesma transação da mudança de estado. O relay publica e marca publicado_em.
create table if not exists outbox (
    id              uuid primary key,
    destino         text        not null,
    tipo            text        not null,
    pedido_id       uuid        not null,
    conteudo        jsonb       not null,
    criado_em       timestamptz not null default clock_timestamp(),
    publicado_em    timestamptz null,
    tentativas      int         not null default 0,
    ultimo_erro     text        null
);

create index if not exists ix_outbox_pendentes on outbox (criado_em) where publicado_em is null;

-- Inbox: uma linha por mensagem processada por consumidor. A chave primária barra o efeito repetido.
create table if not exists inbox (
    mensagem_id     uuid        not null,
    consumidor      text        not null,
    processado_em   timestamptz not null default now(),
    primary key (mensagem_id, consumidor)
);

create table if not exists estoque (
    sku             text primary key,
    disponivel      int  not null check (disponivel >= 0)
);

create table if not exists reservas (
    pedido_id       uuid not null,
    sku             text not null,
    quantidade      int  not null,
    primary key (pedido_id, sku)
);

create table if not exists pagamentos (
    pedido_id       uuid primary key,
    status          text        not null,
    total_centavos  bigint      not null,
    processado_em   timestamptz not null default now()
);
