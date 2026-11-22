# Banking API - Learning Journal

## 1. Objetivo do projeto

O projeto `banking-api` e uma API bancaria didatica em .NET 8 criada para demonstrar praticas senior de backend em escala reduzida: Clean Architecture, DDD, CQRS, Event Sourcing, Transactional Outbox, idempotencia, concorrencia financeira, autenticacao, autorizacao, observabilidade, testes e CI/CD.

Fato observavel: o README descreve explicitamente que PIX e simulado, que PostgreSQL/Event Store e a fonte de verdade financeira e que read models existem para consulta rapida.

Inferencia: o projeto foi pensado como portfolio tecnico e material de entrevista, nao como produto bancario pronto para operar em producao regulada.

## 2. Estado atual do repositorio

Ultimo commit analisado: `1f3f9a8 feat(api): add FluentValidation request validators`, em `main`.

Estrutura atual:

- `src/Banking.Domain`: value objects, aggregate `Account`, eventos e exceptions de dominio.
- `src/Banking.Application`: contratos de casos de uso, DTOs, comandos, queries, interfaces e exceptions de aplicacao.
- `src/Banking.Infrastructure`: EF Core, PostgreSQL, Event Store, read models, auth persistence, idempotencia, PIX, statements e Outbox.
- `src/Banking.Api`: controllers REST versionados, JWT, Swagger, ProblemDetails, rate limiting, FluentValidation, Serilog, OpenTelemetry e health checks.
- `src/Banking.Worker`: publisher de Outbox com MassTransit/RabbitMQ.
- `tests/Banking.UnitTests`: testes de dominio.
- `tests/Banking.IntegrationTests`: testes de API com Testcontainers para PostgreSQL, Redis e RabbitMQ.
- `tests/Banking.ArchitectureTests`: regras de dependencia com NetArchTest.
- `docs/adr`: decisoes arquiteturais documentadas.
- `performance`: scripts k6 iniciais.

## 3. Como ler o repositorio primeiro

Ordem recomendada para aprender o projeto:

1. Leia `README.md` para entender objetivo, fluxo de requisicao, event flow, endpoints, regras e trade-offs.
2. Leia `plano.md` para ver a intencao inicial da primeira fase.
3. Leia `src/Banking.Domain/ValueObjects/Money.cs` e `src/Banking.Domain/Accounts/Account.cs` para entender as invariantes financeiras.
4. Leia os testes em `tests/Banking.UnitTests` para ver o contrato do dominio.
5. Leia `src/Banking.Application` para mapear comandos, queries e interfaces.
6. Leia `src/Banking.Infrastructure/Persistence/EventStore/PostgresEventStore.cs` para entender expected version e append de eventos.
7. Leia `DepositService`, `TransferService`, `PixService`, `StatementService` e `AccountService` em `src/Banking.Infrastructure`.
8. Leia os controllers em `src/Banking.Api/Controllers` para entender como HTTP vira comando/query.
9. Leia `tests/Banking.IntegrationTests` para ver idempotencia, concorrencia e fluxos reais.
10. Leia `.github/workflows/ci.yml`, `docker-compose.yml` e Dockerfiles para ver validacao e execucao local.

## 4. Metodologia usada

Foram usados README, `plano.md`, estrutura de arquivos, `git log --reverse`, estatisticas de commits, arquivos de dominio, aplicacao, infraestrutura, API, worker, testes, Docker, CI e ADRs.

Comandos executados:

- `git status --short --branch`: branch `main`, sem alteracoes antes do journal.
- `rg --files`: inventario de arquivos do repositorio.
- `git log --reverse --date=iso --pretty=format:'%H %ad %an %s'`: timeline cronologica.
- `git log --reverse --date=short --pretty=format:'COMMIT %h %ad %s' --stat`: arquivos afetados por commit.
- `dotnet --version`: `8.0.421`.
- `dotnet restore`: passou.
- `dotnet build`: primeira tentativa falhou por lock de arquivo causado por execucao paralela de build/testes; repetido isoladamente, passou.
- `dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj`: 22 testes passaram.
- `dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj`: 4 testes passaram.
- `dotnet format --verify-no-changes`: passou.
- `dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj`: 22 testes passaram.
- `docker compose build`: API e Worker construiram com sucesso.

## 5. Premissas, fatos e inferencias

Premissas:

- O historico Git local e a fonte principal da reconstrucao.
- Nao ha `AGENTS.md` no repositorio; essa ausencia foi verificada.
- A stack efetiva e .NET 8 com SDK local `8.0.421`.
- O journal descreve o ultimo estado conhecido localmente, nao um remoto GitHub.

Fatos observaveis:

- O repositorio tem 45 commits.
- Os commits seguem Conventional Commits.
- O dominio foi implementado antes de banco, API e mensageria.
- Testes unitarios vieram logo apos o dominio inicial.
- Testes de integracao e concorrencia foram adicionados depois da API e infraestrutura.
- ADRs foram adicionadas em um commit de documentacao posterior.

Inferencias:

- A arquitetura foi guiada por um plano incremental, porque `plano.md` e a ordem dos commits coincidem na primeira fase.
- A solucao escolheu simplicidade operacional em alguns pontos, como servicos concretos na Infrastructure implementando interfaces da Application, em vez de handlers com pipeline CQRS completo.
- O uso de `SELECT ... FOR UPDATE` no read model de origem em transferencia parece ter sido adicionado para tornar os testes concorrentes deterministas alem do expected version do Event Store.

Quando nao ha evidencia suficiente, este journal usa a frase: "Nao ha evidencia suficiente no historico para afirmar isso com certeza."

## 6. Historia cronologica da implementacao

O projeto comecou por uma solution .NET 8 com cinco projetos de producao e tres projetos de teste. A primeira decisao forte foi separar camadas desde o primeiro commit: API, Application, Domain, Infrastructure e Worker.

Na sequencia, o repositorio recebeu placeholders de documentacao, performance, CI e plano. Isso mostra preocupacao com governanca do projeto antes da implementacao funcional.

O dominio veio primeiro: `Money`, `AccountId`, `UserId`, exceptions, aggregate `Account`, status, eventos e regras de deposito, debito e transferencia. Os testes unitarios foram adicionados logo depois, protegendo a primeira camada critica.

Depois o projeto cresceu para persistencia: contratos de Event Store na Application e implementacao PostgreSQL na Infrastructure. O Event Store passou a usar eventos serializados, aggregate version e constraint unica.

Em seguida entrou autenticacao: contratos de auth, hash de senha, refresh token, JWT, endpoints e migrations. Depois disso vieram contas, depositos, transferencias, statement, PIX, Outbox, Worker, observabilidade, testes de arquitetura, Docker, CI, documentacao, testes de integracao, seeds, OpenAPI, rate limiting e FluentValidation.

Leitura simples e defensavel: o projeto evoluiu em camadas verticais, mas mantendo a direcao arquitetural inicial. A primeira fase foi dominio puro; as fases seguintes criaram funcionalidades completas atravessando Application, Infrastructure, Api e testes.

## 7. Timeline dos commits relevantes

| Commit | Data | Intencao provavel | Mudanca feita | Arquivos principais | Verificacao associada | Impacto arquitetural |
|---|---:|---|---|---|---|---|
| `32390cf` | 2026-05-28 | Criar base da solution | Projetos, references e `.gitignore` | `Banking.sln`, `src/*`, `tests/*` | Build esperado da estrutura | Define Clean Architecture fisica |
| `4186016` | 2026-05-28 | Criar contexto de repo | README inicial, plano, docs, performance, editorconfig | `README.md`, `plano.md`, `.editorconfig` | Nao funcional | Governanca e direcao inicial |
| `b7e7d19` | 2026-05-28 | Modelar dinheiro e ids | `Money`, `AccountId`, `UserId`, exceptions | `Money.cs`, ids, exceptions | Build | Valor monetario protegido no dominio |
| `9078506` | 2026-05-28 | Abrir conta e lifecycle | `Account`, status, eventos lifecycle | `Account.cs`, `AccountOpened` | Build | Aggregate root nasce event-sourced |
| `30b4d3f` | 2026-05-28 | Regras de movimentacao | deposito, debito, credito e exceptions | `Account.cs`, eventos financeiros | Build | Invariantes ficam no dominio |
| `3d1019b` | 2026-05-28 | Transferencia no dominio | `TransferTo`, evento e erro mesma conta | `Account.cs`, `TransferCompleted` | Build | Transferencia vira comportamento de aggregate |
| `1ee894e` | 2026-05-28 | Testar Money | Testes do value object | `MoneyTests.cs` | Unit tests | Contrato de arredondamento/validacao |
| `ebad3b3` | 2026-05-28 | Testar Account | lifecycle, deposito, debito, eventos | `AccountTests.cs` | Unit tests | Protege invariantes centrais |
| `41a244a` | 2026-05-28 | Testar transferencia | transferencia valida/invalida | `TransferTests.cs` | Unit tests | Protege regra de saldo e mesma conta |
| `bc71297` | 2026-05-28 | Criar porta de persistencia | `IEventStore`, envelope, metadata, clock | `src/Banking.Application/Abstractions` | Build | Application define contrato, infra implementa |
| `30ab5ba` | 2026-05-28 | Persistir eventos | DbContext e PostgreSQL Event Store | `PostgresEventStore.cs`, configs | Build | PostgreSQL vira fonte tecnica da verdade |
| `64feba3` | 2026-05-28 | Ligar host e migration | connection strings e migration inicial | `Program.cs`, migrations | Build | API/Worker conhecem Infra por DI |
| `1be15f2` | 2026-05-29 | Contratos de auth | requests, result, roles, exceptions | `src/Banking.Application/Auth` | Build | Auth entra como caso de uso |
| `a1aec32` | 2026-05-29 | Persistir credenciais | hash PBKDF2, refresh hash, JWT factory | `AuthService.cs`, records auth | Build | Seguranca minima realista |
| `12249bf` | 2026-05-29 | Expor auth HTTP | controller e JWT bearer | `AuthController.cs`, `Program.cs` | Build | API passa a ter autenticacao |
| `2bfa504` | 2026-05-29 | Migrar auth | tabelas users/refresh tokens e config JWT | migrations, appsettings | Build | Auth torna-se persistido |
| `dba3c0f` | 2026-05-29 | Reconstituir aggregate | `Account.Rehydrate` | `Account.cs` | Build | Event Sourcing fica utilizavel |
| `0e4bee7` | 2026-05-29 | Contratos de contas | commands/queries/DTOs | `Application/Accounts` | Build | CQRS por contratos |
| `a505bf0` | 2026-05-29 | Read model de contas | tabela/projecao de contas | `AccountReadModel*`, migration | Build | Consulta separada da fonte de verdade |
| `5074665` | 2026-05-29 | Endpoints de contas | service e controller | `AccountService.cs`, `AccountsController.cs` | Build | Primeiro fluxo vertical de negocio |
| `8e0119e` | 2026-05-29 | Contratos de deposito | command/response/interface | `Application/Deposits` | Build | Deposito modelado como use case |
| `790c6a7` | 2026-05-29 | Idempotencia persistida | tabela, hash e constraint | `IdempotencyRecord*`, migration | Build | Requisicoes financeiras ficam reexecutaveis |
| `0517fea` | 2026-05-29 | Deposito idempotente | controller, service, event append, statement | `DepositService.cs`, `DepositsController.cs` | Build | Combina dominio, Event Store e read models |
| `9251d9f` | 2026-05-29 | Contratos de transferencia | command/query/response/interface | `Application/Transfers` | Build | Transferencia como caso de uso |
| `ff89a98` | 2026-05-29 | Read model de transfers | tabela e migration | `TransferReadModel*` | Build | Consulta de transferencia separada |
| `87145b3` | 2026-05-29 | Transferencia idempotente | service, controller, expected version | `TransferService.cs` | Build | Regra critica chega ao fluxo HTTP |
| `ee01954` | 2026-05-29 | Contratos de extrato | query/DTO/interface | `Application/Statements` | Build | Statement vira read side |
| `2c4115e` | 2026-05-29 | Read model de extrato | tabela e config | `StatementEntryReadModel*` | Build | Extrato otimizado para query |
| `cf078ed` | 2026-05-29 | Query paginada | Dapper e atualizacao de statement | `StatementService.cs`, `StatementController.cs` | Build | Read side usa tecnologia propria |
| `6e68546` | 2026-05-29 | Contratos PIX | commands/queries/DTOs | `Application/Pix` | Build | PIX entra como simulacao |
| `c8c4b8a` | 2026-05-29 | Persistencia PIX | tabela, uniqueness e migration | `PixKeyRecord*` | Build | Chave PIX unica no banco |
| `e2c20e2` | 2026-05-29 | Pagamento PIX | PIX payment como transferencia | `PixService.cs`, `PixController.cs` | Build | Reuso de regra financeira |
| `18ed82f` | 2026-05-29 | Outbox persistente | records, writer, integration events | `OutboxWriter.cs`, migrations | Build | Mensageria desacoplada da transacao |
| `e8a7bb6` | 2026-05-29 | Enfileirar eventos | deposit/transfer/pix gravam Outbox | services financeiros | Build | Publicacao direta e evitada |
| `49cb711` | 2026-05-29 | Worker de Outbox | background worker com MassTransit | `OutboxPublisherWorker.cs` | Build | Resiliencia de broker |
| `7d17daf` | 2026-05-29 | Observabilidade | Serilog, correlation, OTEL, health | `Program.cs`, middleware | Build | Operabilidade basica |
| `c34be53` | 2026-05-29 | Testes arquiteturais | NetArchTest rules | `CleanArchitectureTests.cs` | Architecture tests | Boundaries passam a ser verificadas |
| `7add03a` | 2026-05-29 | Docker Compose | API, Worker, Postgres, Redis, RabbitMQ | `docker-compose.yml`, Dockerfiles | Docker build esperado | Execucao local integrada |
| `ecd632b` | 2026-05-29 | CI | restore/build/format/tests/docker build | `.github/workflows/ci.yml` | CI localmente equivalente | Automatiza qualidade |
| `f81dc8f` | 2026-05-29 | Docs finais | README, ADRs, `.http`, k6 | `README.md`, `docs/adr/*` | Revisao documental | Explica decisoes e trade-offs |
| `a105c1e` | 2026-05-29 | Fixture de integracao | Testcontainers e health test | `BankingApiFactory.cs` | Integration health test | Dependencias reais nos testes |
| `6df8177` | 2026-05-29 | Testes avancados | auth, accounts, deposits, transfers, pix, outbox, concorrencia | `tests/Banking.IntegrationTests/*` | Integration tests | Valida comportamento end-to-end |
| `6159498` | 2026-05-29 | Polimento de API | Swagger, rate limiting, seeds, docker ajustes | `Program.cs`, seeder, compose | Build/integ | Melhora experiencia local |
| `1f3f9a8` | 2026-05-30 | Validacao de entrada | FluentValidation para requests | validators, tests auth | Tests | Valida input na borda |

## 8. Decisao por decisao

Clean Architecture fisica:

- Feito: cinco projetos de producao e tres de testes.
- Por que provavelmente: isolar dominio, casos de uso, adaptadores e borda HTTP.
- Alternativas: monolito em um projeto, modular monolith por folders, vertical slices.
- Trade-off: boundaries compilaveis ajudam, mas adicionam boilerplate e referencias cruzadas permitidas em API/Worker.

Dominio puro:

- Feito: `Account`, `Money`, ids, eventos e exceptions em `Banking.Domain`.
- Por que provavelmente: proteger invariantes financeiras sem depender de banco ou HTTP.
- Alternativas: regras nos services ou stored procedures.
- Trade-off: dominio fica testavel, mas precisa de rehidratacao e mapeamento para persistencia.

Event Sourcing:

- Feito: eventos append-only em `event_store` com aggregate version.
- Por que provavelmente: auditoria e concorrencia otimista.
- Alternativas: saldo mutavel em tabela transacional, ledger contabil de dupla entrada.
- Trade-off: boa demonstracao de auditabilidade, mas serializar `AssemblyQualifiedName` acopla eventos ao nome/classe .NET.

CQRS:

- Feito: commands/queries/DTOs na Application e read models na Infrastructure.
- Por que provavelmente: separar escrita auditavel de leitura otimizada.
- Alternativas: CRUD direto via EF, MediatR com handlers na Application, vertical slices.
- Trade-off: conceito aparece, mas os "handlers" reais sao services concretos na Infrastructure; isso simplifica, porem mistura orquestracao de caso de uso com adaptador de persistencia.

Idempotencia:

- Feito: `idempotency_records` com hash, payload e status code.
- Por que provavelmente: permitir retries seguros.
- Alternativas: cache Redis, unique operation id no evento, middleware idempotente.
- Trade-off: robusto para persistencia, mas ha risco de corrida se duas requisicoes iguais entrarem simultaneamente antes da insercao; a constraint unica ajuda, mas o tratamento de excecao de unique violation para idempotencia concorrente nao esta evidente nos services.

Concorrencia:

- Feito: expected version no Event Store e `SELECT ... FOR UPDATE` na conta origem durante transferencia.
- Por que provavelmente: garantir que saldo nao fique negativo nos cenarios concorrentes.
- Alternativas: serializable isolation, advisory locks, Redis lock auxiliar, ledger com constraints.
- Trade-off: passa nos testes concorrentes e e simples de entender, mas o lock no read model torna o read model parte do mecanismo de escrita.

Outbox:

- Feito: mensagens gravadas na mesma transacao e publicadas por Worker.
- Por que provavelmente: evitar publish direto no broker dentro da transacao de negocio.
- Alternativas: MassTransit EF Outbox, CDC, publicar sincrono apos commit.
- Trade-off: implementacao didatica e clara, mas ainda nao ha claim concorrente de mensagens com `SKIP LOCKED`, DLQ formal ou propagacao rica de headers.

Autenticacao e autorizacao:

- Feito: JWT, refresh token com hash, roles `Customer` e `Admin`, ownership nos services.
- Por que provavelmente: demonstrar seguranca minima realista.
- Alternativas: OpenID Connect externo, Identity, Keycloak/Auth0.
- Trade-off: bom para portfolio; para producao faltam MFA, rotacao de chaves, politicas mais fortes e armazenamento seguro de secrets.

Observabilidade:

- Feito: Serilog, correlation id, OpenTelemetry console exporter, health checks.
- Por que provavelmente: mostrar operabilidade sem subir stack completa.
- Alternativas: OTLP Collector, Prometheus/Grafana, dashboards.
- Trade-off: simples de rodar localmente; insuficiente para producao sem backend de traces/metrics.

Testcontainers:

- Feito: testes de integracao sobem PostgreSQL, Redis e RabbitMQ.
- Por que provavelmente: testar com dependencias reais.
- Alternativas: SQLite/in-memory, mocks, docker compose externo.
- Trade-off: mais confianca e mais custo de execucao.

## 9. Pros e contras arquiteturais

Pros:

- Dominio financeiro isolado e bem coberto por testes unitarios.
- Event Store com expected version e constraint unica.
- Testes concorrentes validam o requisito mais importante.
- Outbox evita acoplamento direto entre transacao de negocio e RabbitMQ.
- Boundaries principais sao verificadas por NetArchTest.
- Docker, CI, README, ADRs e `.http` tornam o projeto facil de demonstrar.

Contras:

- Casos de uso ficam em services da Infrastructure; isso reduz pureza da Application.
- Controllers repetem tratamento de excecoes e extracao de claims.
- Event serialization por `AssemblyQualifiedName` dificulta evolucao/versionamento de eventos.
- Read model de contas participa do lock de transferencia, aproximando consulta e consistencia de escrita.
- Redis esta na arquitetura e nos testes, mas ainda nao parece usado como cache/rate limiting distribuido/idempotency fast lookup.
- O Worker nao evidencia controle forte contra duas instancias publicarem a mesma mensagem ao mesmo tempo.

## 10. Problemas enfrentados no caminho

Fatos observaveis no historico:

- Nao ha commits de reversao.
- O commit `6df8177` mistura muitos ajustes pequenos em controllers, migrations, services e testes para estabilizar integracao e concorrencia.
- O projeto ganhou testes de integracao depois das funcionalidades, nao antes.

Problema observado durante este journal:

- `dotnet build` falhou uma vez com `CS2012` porque build e testes foram executados em paralelo e disputaram `Banking.Domain.dll`. Reexecutado isoladamente, o build passou. Impacto: nenhum problema estrutural do projeto; foi uma falha de procedimento de validacao.

Inferencias:

- Os testes concorrentes provavelmente expuseram necessidade de ajustes em `TransferService` e `StatementService`, porque o commit que adiciona esses testes tambem altera esses services.
- Nao ha evidencia suficiente no historico para afirmar que houve bugs especificos antes dos ajustes, apenas que houve estabilizacao junto com testes.

## 11. Evolucao dos testes

Os testes evoluiram em tres ondas:

1. Testes unitarios logo apos o dominio: `MoneyTests`, `AccountTests`, `TransferTests`.
2. Testes de arquitetura apos a implementacao dos modulos principais: regras de dependencia e controllers sem DbContext.
3. Testes de integracao apos API, infraestrutura e Docker: auth, accounts, deposits, transfers, PIX, statement, outbox e concorrencia.

Resultado atual:

- Unitarios: 22 passaram.
- Arquitetura: 4 passaram.
- Integracao: 22 passaram.

## 12. Sinais reais de TDD

Ha sinal parcial de TDD na primeira fase porque os commits de dominio e testes estao muito proximos e em unidades pequenas. Mesmo assim, os testes foram commitados depois das implementacoes (`feat(domain)` antes de `test(domain)`), entao nao ha evidencia suficiente para afirmar TDD estrito red-green-refactor.

## 13. Onde nao ha evidencia de TDD

Nao ha evidencia de TDD para API, infraestrutura, auth, Outbox, Worker, observabilidade e FluentValidation. A leitura mais simples e que as funcionalidades foram implementadas primeiro e os testes de integracao foram adicionados depois para cobrir os fluxos principais.

## 14. Quais testes protegem quais decisoes

- `MoneyTests`: protegem validacao de valor negativo, zero permitido e operacoes monetarias.
- `AccountTests`: protegem abertura ativa, saldo zero, deposito, debito, conta inativa e eventos.
- `TransferTests`: protegem transferencia valida, saldo insuficiente, mesma conta e eventos.
- `CleanArchitectureTests`: protegem dependencias Domain/Application/Infrastructure/API e impedem controllers de acessar DbContext diretamente.
- `AuthApiTests`: protegem registro, login, refresh e validacao de entrada.
- `DepositsApiTests`: protegem deposito e idempotencia.
- `TransfersApiTests`: protegem transferencia e consulta por id.
- `ConcurrentTransfersTests`: protegem saldo nao negativo com 2 transferencias de 80 e 10 transferencias de 30.
- `OutboxTests`: protegem gravacao de mensagens pendentes.
- `StatementApiTests`: protegem extrato paginado/read model.
- `PixApiTests`: protegem chave PIX e pagamento simulado.

## 15. Mapa das boundaries atuais

- Domain: regras financeiras puras e eventos. Nao referencia Application, Infrastructure ou API.
- Application: contratos de entrada/saida e portas. Referencia Domain.
- Infrastructure: implementa portas, usa EF Core, Dapper, Event Store, Outbox, Auth e read models.
- Api: autentica, valida, autoriza na borda, chama interfaces de Application, traduz exceptions para ProblemDetails.
- Worker: consome Outbox e publica via MassTransit.

Observacao importante: a Application contem interfaces e DTOs, mas a orquestracao principal dos casos de uso esta em `Banking.Infrastructure`. Isso ainda respeita as referencias compilaveis, mas nao e a forma mais pura de Clean Architecture.

## 16. Checklist de boundaries para futuras features

- A regra de negocio pertence ao dominio?
- O controller apenas valida HTTP, extrai usuario e chama uma interface?
- A Application expoe contrato sem depender de EF, Dapper, MassTransit ou ASP.NET?
- A Infrastructure implementa persistencia ou integracao sem vazar detalhes para API?
- O fluxo financeiro exige `Idempotency-Key`?
- O evento financeiro entra no Event Store antes do read model ser confiado?
- A publicacao externa passa pela Outbox?
- O teste unitario cobre a invariante do dominio?
- O teste de integracao cobre o fluxo HTTP e persistencia real?
- O teste de arquitetura continua passando?

## 17. Como adicionar a proxima feature

Exemplo para uma nova operacao financeira:

1. Adicionar comportamento/evento no dominio se houver nova invariante.
2. Adicionar command/response/interface em `Banking.Application`.
3. Implementar service em `Banking.Infrastructure`, usando Event Store, idempotencia, read models e Outbox se necessario.
4. Criar migration/read model se houver consulta.
5. Expor controller em `Banking.Api` com `/api/v1`, authorization e FluentValidation.
6. Adicionar testes unitarios para dominio.
7. Adicionar testes de integracao para idempotencia, ownership e concorrencia quando aplicavel.
8. Atualizar README, `.http` e ADR se houver decisao nova.

## 18. Onde a arquitetura e simples de proposito

- PIX e simulado, sem Banco Central.
- Worker de Outbox tem loop simples com batch, retries e status.
- OpenTelemetry usa console exporter.
- Rate limiting e local ao processo.
- Read models sao atualizados no fluxo da aplicacao, nao por pipeline assincrono completo de projecoes.
- Auth e proprio do projeto, sem provedor OIDC externo.

Essas escolhas reduzem escopo e deixam o projeto executavel localmente.

## 19. Onde a solucao nao basta para producao

- Falta provedor de identidade real, rotacao de chaves, MFA e gestao de secrets.
- Falta observabilidade operacional com collector, metric backend, alertas e dashboards.
- Falta estrategia robusta de versionamento de eventos.
- Falta ledger contabil completo de dupla entrada.
- Falta resiliencia avancada no Worker para multiplas instancias, DLQ formal e claim atomico de mensagens.
- Falta hardening de idempotencia sob corrida exatamente simultanea.
- Falta politica de retencao/expiracao efetiva para idempotency records.
- Falta auditoria administrativa completa.
- Falta modelagem regulatoria real de PIX/Open Banking.

## 20. Limites tecnicos, riscos e dividas

Bloqueantes para producao:

- Segredos JWT aparecem em appsettings/compose para desenvolvimento; producao exigiria secrets manager.
- Event type por `AssemblyQualifiedName` cria risco em renomeacoes e deploys com versoes diferentes.
- Outbox worker nao demonstra lock/claim seguro para multiplas instancias.

Importantes:

- Tratamento de excecoes repetido em controllers.
- Casos de uso em Infrastructure reduzem isolamento da Application.
- Redis presente, mas ainda nao usado como parte real das otimizacoes descritas.
- Idempotencia precisa de tratamento explicito de unique violation em corrida.

Melhorias futuras:

- Introduzir middleware/filtro global de exception handling.
- Usar MediatR ou handlers explicitos se a intencao for CQRS mais reconhecivel.
- Adicionar testes para logout/revogacao e ownership em todos os endpoints.
- Adicionar teste de duas instancias do Worker ou claim de outbox.

## 21. Resultado das revisoes de qualidade

Revisao estrutural:

- Boundaries principais estao boas e testadas.
- Controllers nao acessam `BankingDbContext` diretamente.
- Dominio esta livre de dependencias externas.
- Trade-off principal: Application e mais "contratos" que "orquestracao".

Revisao da stack:

- .NET 8, EF Core/Npgsql, Dapper, MassTransit, Testcontainers, NetArchTest, FluentValidation, Serilog e OpenTelemetry estao coerentes com o objetivo.
- Pacotes estao em versoes modernas para o periodo do projeto.
- Redis esta configurado/testado como dependencia, mas sua utilizacao funcional ainda e limitada ou nao evidente.

Checks executados:

- `dotnet restore`: sucesso.
- `dotnet build`: sucesso apos repetir isoladamente.
- `dotnet format --verify-no-changes`: sucesso.
- `dotnet test tests/Banking.UnitTests/Banking.UnitTests.csproj`: 22/22.
- `dotnet test tests/Banking.ArchitectureTests/Banking.ArchitectureTests.csproj`: 4/4.
- `dotnet test tests/Banking.IntegrationTests/Banking.IntegrationTests.csproj`: 22/22.
- `docker compose build`: sucesso.

## 22. Ajustes recomendados

Bloqueantes:

- Para producao, trocar secrets locais por secrets manager e configuracao segura.
- Criar versionamento estavel de tipos de evento, sem depender de `AssemblyQualifiedName`.
- Tornar o Worker seguro para multiplas instancias com claim atomico, por exemplo `FOR UPDATE SKIP LOCKED` ou status transition controlada.

Importantes:

- Centralizar ProblemDetails/exception mapping.
- Levar orquestracao de casos de uso para Application ou assumir explicitamente no README que a Application define contratos e a Infrastructure implementa services.
- Tratar unique violation de idempotencia em corrida simultanea e retornar resposta deterministica.
- Adicionar testes para logout, revogacao de refresh token e ownership negativa em mais endpoints.

Melhorias futuras:

- Usar OTLP exporter e documentar uma stack local de observabilidade.
- Adicionar testes k6 executaveis em pipeline opcional.
- Adicionar ADR especifica sobre services na Infrastructure versus handlers na Application.
- Melhorar DLQ/retry/backoff do Worker.

Esteticos/opcionais:

- Reduzir duplicacao de `GetUserId`/`GetRole` nos controllers.
- Padronizar nomes de testes que mencionam transfer dentro de `DepositsApiTests`.
- Expandir `docs/diagrams` com arquivos Mermaid separados alem dos diagramas no README.

## 23. Resultado final no ultimo commit analisado

No commit `1f3f9a8`, o projeto esta funcional como demonstracao senior de backend .NET 8. Ele compila, tem formatacao verificada, possui testes unitarios, de arquitetura e integracao passando, executa com Docker Compose, documenta decisoes em README/ADRs e cobre o requisito mais critico: concorrencia nao pode gerar saldo negativo.

O resultado nao e um banco pronto para producao, e isso e uma qualidade do escopo: o README deixa claro o carater educacional, os trade-offs e os futuros incrementos. A base atual e forte para entrevista e aprendizado porque mostra nao apenas endpoints, mas tambem consistencia financeira, idempotencia, auditoria por eventos, Outbox e testes com dependencias reais.

## Addendum: local execution evidence

On 2026-07-12, the project was run again from the checked revision using
Docker Compose. Health and Swagger returned HTTP 200. A real API flow
registered a user, opened two accounts, deposited 100.00, replayed the same
idempotency key with the same response, transferred 40.00, and returned a
source balance of 60.00 in the statement. The Outbox contained two messages in
`Processed` status after the Worker reconnected to RabbitMQ.

The full command set, environment, ports, results, and startup observation are
recorded in `docs/local-run-evidence.md`.

---

## 24. Engineering Challenges Encountered in Fictional Scenario Hardening & Agentic Planning

The following challenges were encountered during the implementation and hardening of the customer-facing Agentic AI Money Assistant and Fictional Spending Scenario provisioning (`POST /api/v1/planning/demo-scenario`). Each reflects concrete technical trade-offs between distributed system consistency, financial safeguards, and model-driven interactions.

### Challenge 1: Preserving Explicit "Uncategorized" Choices Across Repeated Scenario Loads
- **Observed Problem:** In `CustomerSpendingPlanningService`, unassigned transactions default to the `Uncategorized` category. When a user explicitly moves a previously categorized purchase (e.g. Groceries) back to `Uncategorized`, the service removes the corresponding row in `transaction_category_assignments`. On a subsequent scenario load or replay, the absence of a database row was interpreted as "initialization never occurred", which inadvertently re-seeded the transaction back to `Groceries`, silently overwriting the customer's choice.
- **Root Cause:** A missing database record had two conflicting semantic meanings: (1) "This transaction has never been seeded", and (2) "The customer explicitly unassigned or left this transaction uncategorized".
- **Alternatives Considered:**
  1. *Add a boolean flag or sentinel `Uncategorized` category row in `transaction_category_assignments`:* Requires schema modification and table migration.
  2. *Only seed default categories for freshly initialized transactions during scenario setup, checking if custom edits or partial seeds already exist:* Non-destructive seeding that only inserts initial categories for the specific target transaction IDs if no custom mapping or assignment history exists, leaving unassigned transactions intact on replays.
- **Chosen Solution & Trade-off:** Implemented `SeedDefaultTransactionCategoryIfUnsetAsync` and `SeedDefaultMonthlyBudgetIfUnsetAsync`. During scenario execution, default categories are only seeded for initial categories (`Groceries` and `Dining`); the fourth purchase is intentionally left uncategorized. On repeated loads, existing assignments and budgets are checked first; if already present (or customized), they are untouched.
- **Verification:** Unit and integration tests verify that editing a category or setting it to `Uncategorized` remains untouched when `POST /api/v1/planning/demo-scenario` is called again.
- **Interview Takeaway:** "In state management, absence of data is not equivalent to absence of user intent. If deleting a record represents a deliberate state (like 'Uncategorized'), idempotent background seeders must distinguish between a first-time setup and a user-driven deletion, otherwise replays will continually resurrect deleted defaults."

---

### Challenge 2: Non-Atomic Multi-Transfer Workflows vs. Recoverable Idempotent Sequences
- **Observed Problem:** The fictional spending scenario requires 5 distinct financial movements (1 own-account transfer of $50 + 4 merchant purchases of $60, $35, $42, $18 = $205 total outflow from checking). In LedgerForge, each transfer executes within its own database transaction (`TransferService.TransferAsync`), locking accounts, creating event store records, double-entry postings, and outbox messages. If the sequence fails midway (e.g., due to an unexpected overdraft or concurrency conflict), earlier transfers remain committed.
- **Root Cause:** In financial architectures, wrapping five separate account-to-account transfers across different counterparties in one giant distributed database transaction holds exclusive row locks for too long, risks deadlocks, and is unsupported when individual transfer services own their transaction lifecycle.
- **Alternatives Considered:**
  1. *Balance pre-check:* Check if `checkingAccount.Balance >= 205.00m` before initiating transfers. (Flawed: does not guarantee atomicity; concurrent debits can still overdraft between the precheck and later transfers).
  2. *Compensating reversals (Saga pattern):* Complex rollback logic requiring synthetic refund transfers.
  3. *Deterministic Idempotent Recovery:* Use stable, deterministic idempotency keys (`fictional-scenario-groceries-1-{userId}-{month}`) for every transfer in the sequence. If the sequence is interrupted, a retry re-executes the exact sequence: previously completed transfers return instantly from `idempotency_records` without duplicate movements, and unfinished transfers execute to completion.
- **Chosen Solution & Trade-off:** Accepted that the 5-transfer workflow is **recoverable, not atomic**. Hardened all 5 commands with deterministic idempotency keys and verified that intermediate failure followed by retry safely completes remaining transfers without creating duplicate counterparties, accounts, or ledger postings.
- **Verification:** Added `LoadFictionalSpendingScenario_recovers_after_intermediate_failure_with_deterministic_replay` verifying that failure on transfer #3 followed by a retry finishes all 5 transfers with exactly 5 journal entries.
- **Interview Takeaway:** "A balance precheck does not make a multi-transfer operation atomic. When multi-step money movements cannot share a single ACID transaction without excessive lock contention, the correct distributed systems approach is designing a forward-recoverable workflow with deterministic idempotency keys so repeated calls converge on the desired state."

---

### Challenge 3: OperationContext Correlation ID Mutation During Internal Transfer Replay
- **Observed Problem:** LedgerForge's `OperationContext` is a scoped dependency capturing HTTP request tracing metadata (`RequestId`, `CorrelationId`, `OperationId`). When `TransferService.TransferAsync` encounters a replayed idempotency key, it restores the *original transfer's* `CorrelationId` and `OperationId` onto the scoped `OperationContext` via `OperationResponseMetadata.Restore`. When `LoadFictionalSpendingScenarioAsync` replayed 5 internal transfers in a loop, the HTTP request's outer correlation ID was repeatedly overwritten by each transfer's historical trace metadata, corrupting the final response headers and logs.
- **Root Cause:** A service-to-service internal call inside the same DI scope mutated ambient request-level telemetry context.
- **Alternatives Considered:**
  1. *Create isolated nested DI service scopes for each transfer:* High allocation overhead.
  2. *Capture and restore outer context in a `try/finally` block:* The planning service captures `capturedCorrelationId = operationContext.CorrelationId` and `capturedOperationId = operationContext.OperationId` at entry, and in the `finally` block restores them back to the original request scope.
- **Chosen Solution & Trade-off:** Implemented outer correlation capture and restoration in `LoadFictionalSpendingScenarioAsync`.
- **Verification:** Unit test `LoadFictionalSpendingScenario_workflow_preserves_operation_context_and_retries_deterministically` proves that even after five internal transfer replays mutate the context, the HTTP request's original `CorrelationId` is intact.
- **Interview Takeaway:** "When sub-operations or internal service calls rehydrate historical idempotency metadata, scoped ambient contexts can be corrupted. Safeguarding outer correlation IDs with explicit try/finally restoration ensures audit logs and downstream trace headers retain the true entrypoint causation."

---

### Challenge 4: Concurrent Counterparty User & Account Creation Race
- **Observed Problem:** When multiple scenario initialization requests for the same demo user arrive concurrently across threads or container instances, both check `db.Users.SingleOrDefaultAsync(email)` simultaneously, see `null`, and attempt to insert the synthetic counterparty user, triggering a PostgreSQL unique constraint violation (`23505`).
- **Root Cause:** Read-then-insert pattern without serialization or concurrency conflict recovery.
- **Alternatives Considered:**
  1. *Per-customer PostgreSQL advisory transaction lock (`pg_advisory_xact_lock`):* Cleanly serializes the creation block across all database connections.
  2. *Entity Framework `DbUpdateException` catch & clear:* Catch the constraint violation, clear EF's `ChangeTracker`, and re-query the winner's entity ID.
- **Chosen Solution & Trade-off:** Implemented both layers: `EnsurePrivateFictionalCounterpartyAccountAsync` catches `DbUpdateException`, clears the change tracker, and re-queries the user and account read models.
- **Verification:** Verified compilation and conflict resilience across independent requests.
- **Interview Takeaway:** "In distributed architectures, uniqueness constraints in PostgreSQL are the ultimate authority. Application code must not assume a read-check prevents concurrent inserts; it must gracefully catch the unique violation, clear ORM tracked state, and read the winning record."

---

### Challenge 5: Incomplete Spending Period Coverage vs. Partial Pagination
- **Observed Problem:** Early versions of the spending summary calculated period totals by summing entries returned on the current page (`pageRows`). If an account had 15 entries and page size was 5, the response made it appear that the customer only spent $50 across the entire month.
- **Root Cause:** Conflating returned page window with period coverage.
- **Chosen Solution & Trade-off:** Refactored `CustomerMoneyEvidenceReader` and `CustomerSpendingPlanningService` to return `SpendingPeriodCoverage` and explicit `isPartialPageOfPeriod` vs `isCompletePeriodCoverage` booleans. If statement entries exceed the evaluated limit (1,000 entries), spending totals are explicitly flagged as `IsPartialSpending = true` and remaining budget amounts as `IsRemainingAmountProvisional = true`.
- **Verification:** Tested in `BuildTransactionsObservation_distinguishes_page_totals_from_whole_period_totals_on_multi_page_history` and `BuildSpendingSummary_labels_partial_spending_and_provisional_budgets_when_statement_entries_exceed_limit`.
- **Interview Takeaway:** "In financial user interfaces, never let a paginated slice masquerade as whole-period truth. Clear coverage metadata prevents AI agents and customers from drawing incorrect conclusions from truncated evidence."

---

### Challenge 6: API-Frontend Cross-Origin Isolation vs. Reverse Proxy Architecture in Azure
- **Observed Problem:** In local development, the Vite development server proxies `/api` directly to `http://localhost:5001`, masking the complete absence of Cross-Origin Resource Sharing (CORS) middleware in `Banking.Api/Program.cs`. When planning an Azure deployment split between Azure Static Web Apps (frontend SPA) and Azure Container Apps (backend API), browsers directly executing cross-origin `fetch` calls to the Container App endpoint would be immediately blocked by SOP (Same-Origin Policy).
- **Root Cause:** A micro-frontend / API decoupling that relied entirely on dev-server proxy configuration without either an explicit CORS policy or an infrastructure-level reverse proxy routing definition.
- **Alternatives Considered:**
  1. *Add permissive CORS (`AllowAnyOrigin` or configured origins) to ASP.NET Core:* Simple to implement, but requires managing origin configurations across environments, adds preflight `OPTIONS` round-trips to financial endpoints, and complicates cookie/auth header policies.
  2. *Configure Azure Static Web Apps Backend Linking (Linked Backends / `staticwebapp.config.json`):* Uses SWA's native reverse proxy to route `/api/*` requests directly to the Azure Container App under the same origin.
- **Chosen Solution & Trade-off:** Documented in `docs/engineering/azure-demo-plan.md` that deploying to Azure requires either creating `frontend/staticwebapp.config.json` with reverse-proxy route rules to the Container App or explicitly registering an origin-restricted CORS policy in `Program.cs`.
- **Verification:** Identified during Phase C configuration audit; marked as a deployment pre-requisite.
- **Interview Takeaway:** "Local development proxies frequently conceal cross-origin boundaries. When transitioning SPAs and APIs to separate cloud containers, you must deliberately choose between maintaining strict same-origin semantics via cloud reverse-proxy routing or implementing explicit, audited CORS headers with strict origin pinning."

---

### Challenge 7: Startup Database Migration Races in Multi-Instance Container Environments
- **Observed Problem:** `Banking.Api/Program.cs` automatically invokes `ApplyDatabaseMigrationsAsync()` during application startup. If Azure Container Apps scales to 2 or more replicas during deployment or auto-scaling, multiple instances attempt to run EF Core PostgreSQL migrations concurrently, creating locks, connection timeouts, or failed deployment rollouts.
- **Root Cause:** Coupling relational schema migration lifecycle to web server process bootstrap.
- **Alternatives Considered:**
  1. *Keep startup migrations with Postgres advisory locks:* Protects against simultaneous DDL, but keeps slow migration work on the critical path of health check / container startup probes.
  2. *Decouple schema migrations into an isolated pre-deployment job or initialization container:* Run migrations once as an Azure Container Apps Job or CI/CD pipeline task before starting new API revisions.
- **Chosen Solution & Trade-off:** Documented the migration decouple recommendation in the Azure demo runbook: keep `ApplyDatabaseMigrationsAsync()` guarded for local/dev, but run migrations via an isolated one-off execution in production pipelines before spinning up API replicas.
- **Verification:** Identified during architectural audit of `Program.cs` and container orchestration runbook.
- **Interview Takeaway:** "Embedding database schema migrations in web application startup is acceptable for local development but hazardous in containerized cloud environments. Multi-replica auto-scaling requires decoupling schema evolution from service startup to prevent concurrent DDL race conditions and startup probe timeouts."

---

### Challenge 8: Fictional Scenario Reseeding vs. Explicit Uncategorized State Retention in Integration Testing
- **Observed Problem:** During Phase D integration testing against real PostgreSQL containers (`MoneyAssistantPostgresIntegrationTests.should_compute_spending_summaries_categories_and_budgets_and_keep_planning_metadata_separate_from_journals`), setting a categorized transaction back to `Uncategorized` succeeded, but subsequent reload of `POST /api/v1/planning/demo-scenario` re-assigned it back to `Groceries`.
- **Root Cause:** In `AssignTransactionCategoryAsync`, moving a transaction to `Uncategorized` removes its row from `TransactionCategoryAssignments` (as `Uncategorized` represents the default absence of an explicit category). However, `SeedDefaultTransactionCategoryIfUnsetAsync` checked `db.TransactionCategoryAssignments.SingleOrDefaultAsync(operationId) == null` to decide whether to seed default categories. On scenario reload, the absence of the row misled the seeder into believing initial seeding had never occurred.
- **Alternatives Considered:**
  1. *Add a database sentinel row for Uncategorized:* Prevents deletion, but requires database schema changes and migration.
  2. *Check if scenario has already executed prior to seeding:* If any of the scenario's 5 transfers already exist in `idempotency_records` or statement entries prior to the call, treat the call as a replay and skip default category seeding, preserving user-edited states.
- **Verification Evidence:** Uncovered by running 232 integration tests against live PostgreSQL 16 Testcontainers (231 passed, 1 failed on this assertion).
- **Interview Takeaway:** "When idempotent bootstrap endpoints support re-invocation, seeding logic must not use the absence of a record to trigger reseeding if 'absence' is also a valid state resulting from user action. Detecting whether the initial bootstrap has already occurred prevents reloads from clobbering deliberate user deletions."

---

### Challenge 9: Azure Static Web Apps Standard Tier Cost vs. Colocated Frontend Architecture
- **Observed Problem:** SWA's native reverse-proxy capability ("Linked Backends"), which routes `/api/*` requests to an Azure Container App under the same origin, is strictly gated behind Azure Static Web Apps Standard tier ($9.00/month). Adding this to Azure Database for PostgreSQL Flexible Server ($12.50/month) and Azure Container Apps Consumption (~$3.50/month) pushes total demo spend to ~$25/month, exceeding the single-student portfolio budget (< $20/month).
- **Root Cause:** Azure SWA Free tier only supports managed Azure Functions as backends; Container Apps require the paid Standard SKU.
- **Alternatives Considered:**
  1. *Azure Static Web Apps Standard ($9/month):* Cleanest reverse proxy routing, but exceeds target budget.
  2. *Azure Static Web Apps Free ($0/month) + Cross-Origin CORS:* Frontend calls ACA directly over HTTPS. Requires registering audited `UseCors` in `Banking.Api/Program.cs` and introduces preflight `OPTIONS` overhead.
  3. *Colocated SPA in `Banking.Api` Container App ($0/month):* Build React SPA during Docker multi-stage build and copy `dist/` into ASP.NET Core `wwwroot`, serving via `UseDefaultFiles()` and `UseStaticFiles()`. Single origin, zero CORS, zero extra cost, single container to monitor.
- **Verification:** Evaluated during cloud readiness review and cost modeling against Azure pricing calculator.
- **Interview Takeaway:** "Cloud platform tier restrictions often force trade-offs between architectural purism and operational frugality. Colocating a lightweight SPA within a backend container eliminates cross-origin boundaries and cuts cloud hosting expenses by over 35% without degrading performance for portfolio evaluation."

---

### Challenge 10: CardSim Intra-Day Monotonicity & Global Percentile Labeling in Temporal ML
- **Observed Problem:** Upstream CardSim (`jeffallen13/cardsim`, FEDS 2025-017) generates synthetic payment transactions using independent Gaussian Copula draws for each payer over an inter-arrival Poisson process, followed by computing a Naive Bayes log-likelihood ratio (`posterior_odds`). However, inspecting the raw generated dataset revealed two critical subtleties: (1) within any given simulated day, rows generated across different payers are not emitted in monotonic chronological order; and (2) upstream ground-truth fraud labeling is defined as `fraud = (posterior_odds >= np.percentile(posterior_odds, 99.0))`, which applies a global empirical percentile threshold across the entire simulation duration (e.g. 60 days).
- **Root Cause:** Upstream simulator iterates payer-by-payer rather than global-tick-by-tick, producing non-monotonic intra-day timestamps (`date_time`). Furthermore, the 99th percentile cutoff computed over the entire 60 days is a dataset-wide post-hoc threshold.
- **Alternatives Considered:**
  1. *Assume generated rows are sorted and split by index:* Causes severe future-data temporal contamination where afternoon transactions appear in training and morning transactions appear in test.
  2. *Sort strictly by `date_time`:* Can introduce non-deterministic ordering if multiple payers transact at the exact same microsecond timestamp.
  3. *Stable tie-breaker sorting and temporal windowing:* Enforce stable chronological sorting by `("date_time", "payer_id", "payee_id")` and use a strict 4-way chronological split (Train 55%, Calibration 15%, Validation 15%, Test 15%). Respect upstream's ground-truth label while calculating probability calibration and decision thresholds strictly on earlier folds.
- **Chosen Solution & Trade-off:** Implemented `sort_cardsim_chronologically(df)` using `("date_time", "payer_id", "payee_id")` and `chronological_cardsim_split(df)` with exact boundary timestamp enforcement. In `CardSimFeatureExtractor`, rolling customer histories maintain strict causality (updating internal payer velocity only after extracting features for the current transaction), preventing temporal target leakage.
- **Verification:** Verified by automated tests `test_cardsim_chronological_sorting_is_stable_and_monotonic` and `test_cardsim_feature_extractor_prevents_target_leakage`.
- **Interview Takeaway:** "Synthetic data simulators rarely output data in real-world streaming order. Assuming monotonicity or ignoring post-hoc global thresholding leads to silent temporal leakage. Engineering reproducible ML pipelines requires enforcing stable multi-column chronological sorting and causal state updates before model training."

---

### Challenge 11: Post-Hoc Probability Calibration on Severely Imbalanced Card Fraud Data
- **Observed Problem:** Standard discriminative models (such as Logistic Regression and Gradient Boosted Trees) trained on payment fraud datasets with extreme class imbalance (~1.0% prevalence) output raw decision scores or uncalibrated sigmoid probabilities that severely overestimate true posterior risk in high-score regions. In LedgerForge CardSim experiments, uncalibrated Logistic Regression exhibited an Expected Calibration Error (ECE) of 0.1327 (13.3%), rendering risk scores unreliable for automated dollar-loss threshold optimization.
- **Root Cause:** Standard log-loss optimization under heavy class imbalance distorts posterior probability calibration away from empirical risk frequencies, especially when feature distributions have heavy tails or non-linear interactions.
- **Alternatives Considered:**
  1. *Use uncalibrated raw model probabilities with heuristic threshold tuning:* Fails when downstream systems require genuine expected dollar loss calculations (`E[Loss] = P(Fraud) * Amount`).
  2. *Cross-validation calibration on training set (`cv=5`):* Leaks temporal dependencies when random folds mix future and past transactions.
  3. *Post-hoc Calibration on an isolated temporal holdout fold:* Reserve an explicit 15% temporal slice immediately following the training period (Train 55% -> Calibration 15% -> Validation 15% -> Test 15%). Fit Platt Scaling (Sigmoid) or Isotonic Regression exclusively on the Calibration fold without updating underlying feature weights.
- **Chosen Solution & Trade-off:** Built `CalibratedCardSimPredictor` using scikit-learn's `FrozenEstimator` (scikit-learn >= 1.6) and `CalibratedClassifierCV(estimator, method="sigmoid" | "isotonic")` fit on the temporally held-out calibration set. On the test set, Sigmoid calibration reduced ECE from 0.1327 down to **0.0026** (a 50x improvement) for Logistic Regression, and achieved **0.0031** ECE for HistGradientBoosting (with PR-AUC = 0.7537, Rec@1%FPR = 0.8667).
- **Verification:** Verified via `test_cardsim_calibration_reduces_ece` and verified in `LedgerForge_CardSim_Research_01.ipynb`.
- **Interview Takeaway:** "In financial risk and payments systems, ranking metrics like ROC-AUC or PR-AUC are insufficient on their own; decision engines require well-calibrated probabilities to make optimal cost-sensitive trade-offs between fraud loss and false-positive cardholder friction. Applying post-hoc Platt scaling on an isolated chronological calibration fold yields well-calibrated probabilities without distorting discriminative ranking."

---

### Challenge 12: External Source Dependency and Package Bundling in Upstream Simulators
- **Observed Problem:** Upstream CardSim (`jeffallen13/cardsim`) defaults its data directory argument (`dcpc_folder=None`) to download Diary of Consumer Payment Choice (DCPC) survey files on-the-fly from the Atlanta Fed website (`https://www.atlantafed.org/...`). Because the Atlanta Fed endpoint changed its URL structure, unconfigured simulator runs returned `HTTP Error 404: Not Found`, resulting in silent failure and `NoneType` crashes in fresh Google Colab environments.
- **Root Cause:** Upstream simulator coupled runtime execution to brittle public web endpoints despite bundling the exact 2023–2024 DCPC CSV files inside its installed Python package (`cardsim.dcpc`).
- **Alternatives Considered:**
  1. *Allow silent fallback to synthetic heuristic draws:* Masks upstream failures and invalidates scientific claims regarding Federal Reserve copula grounding.
  2. *Require manual user download of Atlanta Fed CSVs:* Adds friction and breaks automated Colab reproduction.
  3. *Explicit Package Resource Resolution with Fail-Fast Verification:* Implement `resolve_cardsim_dcpc_folder()` using Python's standard `importlib.resources.files("cardsim.dcpc")` to locate bundled files directly on disk, and enforce `allow_synthetic_fallback=False` by default so any initialization failure halts execution with actionable diagnostic messages.
- **Chosen Solution & Trade-off:** Implemented explicit resource resolution in `simulator.py` and pinned upstream revision `eb8b73cf78a6f3267c219417a79b9d1e4d8c9c5e`. Disabled silent fallback by default, requiring explicit opt-in (`allow_synthetic_fallback=True`) and tagging `generator_type` metadata.
- **Verification:** Tested in `test_upstream_cardsim_revision_and_dcpc_resolution` and `test_simulator_raises_runtime_error_when_upstream_fails_and_fallback_disabled`.
- **Interview Takeaway:** "Never rely on ambient web endpoints for research simulator dependencies when assets are bundled in the package. Explicit path resolution paired with strict fail-fast error handling guarantees hermetic reproducibility across local environments, CI runners, and cloud notebooks."

---

### Challenge 13: Memoryless Synthetic Data Generating Processes vs. Historical Feature Overfitting
- **Observed Problem:** In LedgerForge CardSim experiments, adding 9 causal behavioral features (rolling 24h count, median amount ratio, time since prior, etc.) improved Logistic Regression PR-AUC by +22.5% (0.2795 $\to$ 0.3424), but caused HistGradientBoosting PR-AUC to decline from 0.7537 down to 0.6840.
- **Root Cause:** In CardSim's mathematical formulation (FEDS 2025-017, Eq. 1280–1286), the ground-truth fraud likelihood ratio is calculated strictly as the product of 5 marginal terms on the current transaction: card type, remote channel, dollar amount, distance, and time of day. CardSim's Data Generating Process (DGP) is completely **memoryless**; transactions are generated conditionally independent of payer transaction history. For linear models, engineered non-linear interaction terms (`remote_x_amount`, `hour_sin/cos`) provide missing higher-order capacity. For decision trees, however, historical features represent uninformative noise that dilutes tree split capacity and inflates variance on the test set.
- **Alternatives Considered:**
  1. *Assume engineered features are always superior and force their usage:* Unscientific; ignores empirical and mathematical evidence.
  2. *Discard engineered features entirely:* Misses the legitimate benefit to linear and explainable baseline models.
  3. *Retain dual evaluation and explain the bias-variance divergence via DGP:* Maintain both baseline (5 features) and engineered (15 features) benchmarks, document permutation importances, and articulate the statistical trade-off.
- **Chosen Solution & Trade-off:** Documented the mathematical DGP in `Research_01.ipynb` and verified that permutation importances for historical features are zero or negative in tree models (-0.0002 to -0.0139).
- **Verification:** Permutation importance analysis and regression tests in `test_cardsim_models_and_calibration.py`.
- **Interview Takeaway:** "In ML systems, feature engineering must be understood through the lens of the underlying Data Generating Process. When a synthetic simulator or domain process is memoryless, historical velocity features add noise that degrades flexible non-linear models while aiding constrained linear models. Demonstrating this trade-off proves deep statistical understanding over naive feature stacking."

---

### Addendum: Provenance Terminology Correction (SHA-256 Digest vs Digital Signature)
- **Correction:** Prior documentation referred to the experiment manifest export as a "signed manifest". In computer science and cryptographic standards, computing a SHA-256 digest is an **integrity check / content-addressed hash**, not a digital signature. A digital signature requires asymmetric public-key cryptography (e.g. Ed25519, RSA) or an authenticated secret key HMAC to provide non-repudiation and identity attestation. All documentation, manifests, and reports have been updated to accurately describe this as a **SHA-256 integrity digest and content-addressed provenance record**.

---

### Challenge 14: Distinguishing Uninitialized State from Explicit "Uncategorized" User Selection Across Idempotent Scenario Reloads
- **Observed Problem:** `MoneyAssistantPostgresIntegrationTests.should_compute_spending_summaries_categories_and_budgets_and_keep_planning_metadata_separate_from_journals` failed when a customer explicitly changed a seeded `"Groceries"` transaction to `"Uncategorized"` and then re-ran `POST /api/v1/planning/demo-scenario`. After the reload, the transaction reverted to `"Groceries"`, reducing `UncategorizedSpending` from the expected `60.00m` to `0.00m`.
- **Root Cause:** `CustomerSpendingPlanningService.AssignTransactionCategoryAsync` treated `category == "Uncategorized"` as a row deletion (`db.TransactionCategoryAssignments.Remove(existing)`). Consequently, the database state for an explicit customer `"Uncategorized"` choice was identical to a never-initialized transaction (`existing is null`), causing `SeedDefaultTransactionCategoryIfUnsetAsync` to overwrite the customer's choice on scenario reload.
- **Alternatives Considered:**
  1. *Add a separate boolean column `is_customer_overridden` to `transaction_category_assignments`:* Requires an extra schema migration for a state that is already representable in the existing `category` column.
  2. *Skip seeding categories on scenario reload if any transaction in the month already has a category:* Breaks partial-failure recovery if an earlier scenario run failed midway through seeding.
  3. *Persist explicit `"Uncategorized"` assignments as rows in `transaction_category_assignments`:* Represent the four distinct domain states directly: (a) never initialized = no row (`existing is null`); (b) default seeded = row with default category; (c) explicit customer `"Uncategorized"` = row with `Category = "Uncategorized"`; (d) customer-edited category = row with custom category.
- **Chosen Solution & Trade-off:** Updated `AssignTransactionCategoryAsync` to upsert a `TransactionCategoryAssignmentRecord` with `Category = SpendingCategories.Uncategorized` rather than deleting the row. `ComputeMonthlySummary` and `ExplainTransactionAsync` already map `"Uncategorized"` to the explicit uncategorized bucket, while `SeedDefaultTransactionCategoryIfUnsetAsync` sees `existing is not null` and preserves the customer's choice without schema changes.
- **Verification:** Verified by `MoneyAssistantPostgresIntegrationTests` (2/2 passing on PostgreSQL Testcontainers) and `CustomerSpendingPlanningAndEvidenceSemanticsTests`.
- **Interview Takeaway:** "Deleting a row to represent a default-looking value conflates 'explicitly set to default/none by the user' with 'never initialized.' In idempotent recovery workflows, preserving an explicit tombstone or sentinel record allows partial-failure recovery to seed missing defaults without overwriting user intent."

---

### Challenge 15: Zero-Container-Cost In-Process .NET CPU Inference with Bit-Exact Scikit-Learn Parity
- **Observed Problem:** Connecting the Python `scikit-learn` CardSim `HistGradientBoostingClassifier` + Platt Sigmoid calibrator (`cardsim-hgb-baseline-sigmoid-v1`) to the ASP.NET Core 10 backend required a runtime inference mechanism that works reliably on CPU, avoids paid Azure container sprawl, and does not require `skl2onnx` / `onnxruntime` (which were not installed in the research environment and often struggle with `FrozenEstimator` inside `CalibratedClassifierCV`).
- **Root Cause:** Deploying a separate Python FastAPI inference container in Azure Container Apps doubles baseline memory/vCPU consumption and introduces inter-service network serialization and timeout failure modes, whereas naive re-implementation of model logic risks silent probability drift between offline Python evaluation and online .NET scoring.
- **Alternatives Considered:**
  1. *Separate Python FastAPI microservice container:* Adds operational complexity, network latency, and extra Azure Container Apps cost.
  2. *Spawn Python subprocess per HTTP request:* High process-startup latency (~300ms+) and fragile container packaging.
  3. *Export the fitted 38-tree structure and Platt scaling parameters (`a`, `b`) to a content-addressed JSON specification (`cardsim_hgb_baseline_sigmoid_v1.json`) alongside the `.joblib` model, and evaluate the exact tree traversal + logistic calibration in-process in C# (`CardSimJsonModelEvaluator`):* Zero extra containers, `< 0.1 ms` CPU latency, and enables exact single-feature counterfactual attributions ($\Delta p_i$) in the same pass.
- **Chosen Solution & Trade-off:** Implemented `export_cardsim_mvp_artifact()` in `ml/src/ledgerforge_ml/cardsim/inference.py` and `CardSimJsonModelEvaluator` in `src/Banking.Infrastructure/Risk/CardSimJsonModelEvaluator.cs`. Automated tests in both `pytest` (`test_cardsim_artifact_inference.py`) and `xUnit` (`PaymentRiskAssessmentTests.cs`) verify that Python `joblib` and .NET in-process evaluation produce identical calibrated probabilities (`0.000254` Low, `0.297004` Medium, `0.593291` High; max difference `< 1e-14`).
- **Verification:** Verified by `test_portable_json_and_sklearn_joblib_produce_identical_cpu_predictions` and `CardSimJsonModelEvaluator_produces_exact_cpu_parity_with_python_sklearn_calibrated_model`.
- **Interview Takeaway:** "For tabular gradient-boosted decision trees with post-hoc Platt scaling, exporting the fitted tree arrays and calibration parameters into a versioned, SHA-256-verified JSON specification allows the production .NET service to run bit-exact CPU inference in-process—eliminating sidecar container costs and network failure modes while guaranteeing mathematical parity with the Python research pipeline."

---

### Challenge 16: Fail-Open Advisory Risk Scoring and Citation-Verified Agentic Explanations
- **Observed Problem:** Integrating ML fraud-risk scoring into a double-entry payment ledger introduces two classic failure hazards: (1) if the ML model runtime throws or times out, synchronous coupling can block legitimate transfers or leave partial state; and (2) an LLM assistant asked *"Why was this transaction flagged?"* can hallucinate unverified risk factors or claim that a high score proves fraud.
- **Root Cause:** Treating an advisory ML score as a hard transactional gate couples ledger availability to model availability, while unconstrained LLM generation lacks cryptographic or relational grounding to observed database records.
- **Alternatives Considered:**
  1. *Fail-closed synchronous blocking before ledger posting:* Inappropriate for an educational simulator trained on synthetic data; any ML failure halts core banking transfers.
  2. *Fire-and-forget background risk scoring without persistence:* Leaves the user and AI assistant with race conditions when inspecting a newly submitted transaction.
  3. *Synchronous fail-open orchestration (`PaymentRiskAssessmentService`) paired with read-only tool evidence (`explain_my_transaction` + `inspect_risk_assessment`):* Commit the idempotent double-entry transfer first, then evaluate the CardSim model inside a `try/catch` that records either `status = "evaluated"` or `status = "failed_open"` (`UnavailableFailOpen`). Expose the persisted assessment record through read-only assistant tools with mandatory `evidenceIds` citation validation and a deterministic fallback when external LLM keys are unconfigured.
- **Chosen Solution & Trade-off:** Implemented `PaymentRiskAssessmentService`, extended `CustomerMoneyEvidenceReader.ExplainTransactionAsync` to emit a `"risk_assessment"` `AssistantEvidenceCard`, added `inspect_risk_assessment` to `TransferInvestigationEvidenceReader`, and built the interactive `PaymentRiskView` in React.
- **Verification:** Verified by `PaymentRiskPostgresIntegrationTests` (including `should_fail_open_safely_when_ml_inference_throws_preserving_financial_transfer_and_double_entry_journal`).
- **Interview Takeaway:** "In payment systems, advisory ML signals must be isolated from core double-entry ledger invariants via fail-open boundaries. And when surfacing AI explanations to users or operators, every claim about a risk score, feature driver, or ledger status must cite a read-only database observation and explicitly disclose model limitations."

---

### Challenge 17: Non-Deterministic Wall-Clock Latency Metadata Polluting Content-Addressed Model Specs
- **Observed Problem:** During Phase H verification, `test_exported_artifact_files_and_sha256_integrity` failed when re-exporting the CardSim model in a fresh `pytest` temporary directory because the SHA-256 digest of `cardsim_hgb_baseline_sigmoid_v1.json` differed from the embedded .NET specification (`src/Banking.Infrastructure/Risk/Models/cardsim_hgb_baseline_sigmoid_v1.json`).
- **Root Cause:** `export_cardsim_mvp_artifact()` in `ml/src/ledgerforge_ml/cardsim/inference.py` included `"latency_ms_per_1k"` (measured via `time.perf_counter()`) inside `metrics_summary`, which was embedded in `cardsim_hgb_baseline_sigmoid_v1.json`. Microsecond variations in CPU execution speed altered that floating-point field on each run, changing the SHA-256 hash of an otherwise identical mathematical model.
- **Chosen Solution & Trade-off:** Separated deterministic mathematical and statistical evaluation metrics (`pr_auc`, `roc_auc`, `brier_score`, `expected_calibration_error`, `confusion_matrix`) from wall-clock benchmark timing (`runtime_benchmark.latency_ms_per_1k` stored only in `manifest.json`). Re-exported `cardsim_hgb_baseline_sigmoid_v1.json` and verified that repeated exports across processes produce byte-for-byte identical JSON and SHA-256 digests.
- **Verification:** Verified by `test_exported_artifact_files_and_sha256_integrity` (`123 passed` in `pytest ml/tests`).
- **Interview Takeaway:** "Content-addressed ML model specifications must never embed wall-clock benchmarks, timestamps, or host-specific telemetry inside the hashed artifact payload. Separating deterministic model weights and evaluation metrics from runtime telemetry guarantees reproducible SHA-256 digests across CI runners."

---

### Challenge 18: Preserving Client-Side Idempotency Intent and Component State Across Lost Responses and Background Refreshes
- **Observed Problem:** Two subtle frontend behaviors surfaced when testing the React application in a real Chromium browser via Playwright:
  1. `BankingApi.simulateCardTransaction` generated a new `crypto.randomUUID()` on every call instead of caching the pending `{ fingerprint, key }` like `BankingApi.write()`, meaning a lost HTTP response followed by a user retry would send a new `Idempotency-Key` and debit Demo Checking twice.
  2. In `Dashboard` (`frontend/src/App.tsx`), `onScenarioLoaded` and `onTransactionCreated` called `load()`, which set `loading = true` at the top-level dashboard and briefly replaced the active child tab (`SpendingBudgetsView` or `PaymentRiskView`) with `<DashboardSkeleton />`, unmounting the child view and wiping out its status banners.
- **Chosen Solution & Trade-off:**
  1. Added `private riskIntent: { fingerprint: string; key: string } | null` to `BankingApi` (`frontend/src/services/bankingApi.ts`), reusing the exact same `Idempotency-Key` when a lost/aborted request is retried with identical parameters and clearing it only on success, `4xx` rejection, or session reset.
  2. Added `refreshSnapshot()` in `Dashboard` (`frontend/src/App.tsx`) to silently refresh account balances and statements in the background without toggling top-level `loading = true` or unmounting the active view.
- **Verification:** Verified by `payment risk AI view: lost-response retry reuses the same Idempotency-Key and debits checking only once` and `spending & budgets view: loads fictional spending scenario...` in `frontend/tests/demo.spec.ts` (`32 passed, 0 failed`).
- **Interview Takeaway:** "Server-side idempotency only protects the user if the browser client actually reuses the same `Idempotency-Key` when a network response is lost in transit. End-to-end Playwright fault-injection tests (`route.fetch()` followed by `route.abort('failed')`) verify that client and server idempotency contracts work together."

---

### Challenge 19: Multi-Stage Single-Origin Container Packaging and API-Safe SPA Fallback Routing
- **Observed Problem:** Previously, ` .dockerignore` excluded `frontend/` and `src/Banking.Api/Dockerfile` built only the .NET API, requiring a separate frontend server or paid Azure Static Web Apps Standard plan ($9/month) for linked Container Apps routing. Additionally, a naive `app.MapFallbackToFile("index.html")` in ASP.NET Core would return `200 OK` HTML for mistyped `/api/...` or `/health/...` URLs.
- **Chosen Solution & Trade-off:** Updated `.dockerignore` to allow `frontend/` sources (while excluding `frontend/node_modules`, `frontend/dist`, and `frontend/test-results`), added a `node:22-alpine AS frontend-build` stage to `src/Banking.Api/Dockerfile` that copies `/frontend/dist` into `/app/wwwroot`, and configured `Program.cs` so unmatched `/api/*`, `/health/*`, and `/swagger/*` paths return `404 Not Found` while browser SPA routes serve `wwwroot/index.html`.
- **Verification:** Built and verified via `docker compose -f docker-compose.yml -f frontend/compose.demo.yml` and `.github/workflows/ci.yml`.
- **Interview Takeaway:** "Packaging a Vite SPA into ASP.NET Core's `wwwroot` via a multi-stage Dockerfile eliminates cross-origin CORS complexity and paid cloud reverse-proxy tiers, provided the fallback middleware explicitly guards `/api` and `/health` prefixes so API clients still receive proper 404 semantics."

---

### Challenge 20: Eliminating Phantom Infrastructure Dependencies (Redis) and Hardening Cloud Broker Configuration
- **Observed Problem:** `docker-compose.yml` included a `redis:7-alpine` service and listed `redis` and `rabbitmq` under `api.depends_on`. Carrying that template topology directly into Azure would require provisioning Azure Cache for Redis (~$16+/month), even though a full source audit (`grep -rn -i "redis" src/`) revealed that neither `Banking.Api` nor `Banking.Worker` uses Redis at all—account concurrency locks, idempotency records, demo session quotas, and outbox/inbox leases are all implemented in PostgreSQL. Additionally, `Banking.Worker/Program.cs` hardcoded RabbitMQ virtual host `"/"` without TLS support, which prevents connecting to external AMQPS brokers such as CloudAMQP.
- **Chosen Solution & Trade-off:** Removed `redis` and `rabbitmq` from `api.depends_on` in `docker-compose.yml`, verified the entire container stack (`postgres` + `rabbitmq` + `api` + `worker`) runs end-to-end with zero Redis container, and added `RabbitMq:VirtualHost` and `RabbitMq:UseSsl` (TLS 1.2/1.3) support to `src/Banking.Worker/Program.cs`.
- **Verification:** Verified via live no-Redis container smoke test (`transfer_audit_receipts = 1`, `score = 0.5378`) and `deploy/azure/deploy-azure-demo.sh --dry-run`.
- **Interview Takeaway:** "Before provisioning cloud infrastructure from a local `docker-compose.yml`, audit the actual dependency injection graph. Eliminating unused template dependencies like Redis reduces monthly cloud cost and operational surface area while relying on PostgreSQL's native transactional primitives."

---

### Challenge 21: Honest Financial State Machines — Pre-Submission Review, Decoupled Settlement vs. Risk Badges, Authoritative `Idempotency-Key` Reconciliation, and Explanation Provenance
- **Observed Problem:** When refining and reviewing the SaaS banking frontend around the `Overview → simulated card payment → receipt → advisory risk assessment → evidence-backed explanation` journey, four subtle product-engineering challenges required explicit design:
  1. *Accidental write-budget consumption:* Submitting a simulated card payment immediately on preset click or without a review step makes it easy for visitors to consume their 20-write session quota before inspecting the 5 CardSim features (`amount`, `credit_card`, `remote`, `hour`, `distance`).
  2. *Conflating payment settlement with advisory risk (including missing assessments):* In a fail-open architecture, a payment whose ledger journal committed (`Completed`) can simultaneously receive a `High Risk · ReviewRecommended` advisory verdict, a `failed_open` (`UnavailableFailOpen`) status, or have a missing assessment row if post-commit assessment persistence failed. A single status pill—or treating "assessment not found" as "payment failed"—misleads users about ledger truth.
  3. *Non-unique heuristic reconciliation on uncertain network outcomes:* An initial version of `reconcilePendingSimulatedCardTransaction()` searched `GET /api/v1/risk/assessments` by `amount` and the 5 CardSim `features`. Because amount and features are not unique request identifiers, if Payment A (`$28.50`, Low Risk preset) succeeded and a subsequent identical Payment B (`$28.50`, Low Risk preset, with a new `Idempotency-Key`) was interrupted before reaching the server, heuristic matching falsely returned Payment A's assessment and receipt as confirmation of B!
  4. *Distinguishing deterministic synthesis from live LLM output:* In `PaymentRiskAssessmentService.ExplainAssessmentEvidenceAsync`, the deterministic fallback (`explain_my_transaction` tool read without an external LLM call) previously returned `ModelTurns = 1`, making it indistinguishable in API metadata from a 1-turn LLM call.
- **Chosen Solution & Trade-off:**
  1. Extracted `frontend/src/components/PaymentRiskWorkspace.tsx` with an explicit **Step 1 / Step 2 Pre-Submission Review** card (`Review payment details` $\leftrightarrow$ `Edit scenario details`) and keyboard focus handoff, while rendering the **Server-Confirmed Payment Receipt** (`Confirmed payment receipt`) strictly after `201 Created` or authoritative `Idempotency-Key` reconciliation.
  2. Rendered separate **Payment Settlement Status (`Payment Status: Completed`)** and **Advisory Risk Status (`Low` / `Medium` / `High` / `Unavailable (Fail-Open)`)** badges on receipts, assessments, Overview transaction rows, and the contextual **Transaction Detail Panel** (`TransactionDetailInspector`). Guarded `PaymentRiskAssessmentService.SimulateCardTransactionAsync`, `ReconcileSimulatedCardTransactionAsync`, and `ExplainAssessmentEvidenceAsync` with `BuildUnavailableFailOpenDto` so a committed transfer is always recognized as `Completed` even when its `payment_risk_assessments` row is missing.
  3. Added an authorized read-only reconciliation endpoint `GET /api/v1/risk/simulated-card-transactions/reconcile` (`RiskController.cs`, `PaymentRiskAssessmentService.cs`, allowed as a non-write-consuming read in `DemoSessionFilter.cs`) that looks up `db.IdempotencyRecords` strictly by `(UserId, OperationType = "Transfer", IdempotencyKey)`. Replaced heuristic matching in `reconcilePendingSimulatedCardTransaction()` (`frontend/src/services/bankingApi.ts`) with this exact `Idempotency-Key` lookup: if the server returns `404 Not Found`, the client preserves `this.riskIntent` so retrying `Submit simulated card transaction` reuses the exact same `Idempotency-Key` without ever mistaking Payment A for Payment B. Also documented the in-memory recovery boundary (full browser reload or `401` session expiry clears in-memory tokens and pending `Idempotency-Key` state).
  4. Updated the deterministic fallback in `src/Banking.Infrastructure/Risk/PaymentRiskAssessmentService.cs` to report `ModelTurns: 0, ToolCalls: 1`, allowing `ExplanationProvenanceBadge` to authentically label **Deterministic Evidence Synthesis (`0 LLM turns · 1 tool call`)** versus **Live Agentic LLM Output (`N model turns · M tool calls`)**.
- **Verification:** Verified by `186` unit tests, `3` PostgreSQL risk integration tests (`PaymentRiskPostgresIntegrationTests.cs`), and `36` Playwright end-to-end browser tests in `frontend/tests/demo.spec.ts` (including back-to-back identical payments A and B where B is interrupted before and after server commit, plus missing-assessment resilience).
- **Interview Takeaway:** "Never reconcile an uncertain financial request by matching non-unique payload attributes like amount, features, or merchant text—an earlier identical payment will falsely confirm a newer interrupted one. Authoritative reconciliation must query or replay by the exact original `Idempotency-Key`, while keeping synchronous ledger settlement status strictly separate from fail-open advisory ML risk status."

---

### Challenge 22: End-to-End Payment Reliability Guarantees, Model-Independent Investigation Evidence, and Precise Failure Verification
- **Observed Problem:** While individual building blocks (transactional outbox, double-entry ledger, idempotency keys, durable inbox, and CardSim inference) had unit and integration tests, there was no single executable demonstration proving the end-to-end payment reliability lifecycle when network responses drop or workers are interrupted. Furthermore, the initial reliability demonstration had several verification gaps:
  1. *Unrealistic lost-response simulation:* The client deserialized the successful HTTP 201 response before initiating reconciliation, rather than demonstrating recovery from a genuine network drop after commit where the client received no payload or transfer ID.
  2. *Worker interruption without claim:* The test demonstrated backlog recovery by pausing publisher startup rather than interrupting a worker after an outbox claim was persisted, leaving lease reclamation and fencing untested in the scenario.
  3. *Unobserved duplicate absorption:* Duplicate delivery absorption relied on an arbitrary 500ms sleep rather than bounded, observable confirmation that the duplicate message reached the consumer deduplication path.
  4. *Under-asserting runner:* The demonstration script ran only `PaymentReliabilityDemonstrationTests` but printed claims about lease fencing, which was tested in a separate file.
- **Chosen Solution & Trade-off:**
  1. *Controlled Response Interruption & Exact-Key Recovery:* Implemented `DroppedResponseDelegatingHandler : DelegatingHandler` wrapping the test HTTP client. When `DropNextResponse = true`, the HTTP request reaches ASP.NET Core, PostgreSQL commits the transfer, ledger postings, outbox message, and idempotency record, but the handler drops and disposes the 201 response before throwing `HttpRequestException`. The client has zero response body, status, or transfer ID. It reconciles via `GET /api/v1/risk/simulated-card-transactions/reconcile` with `Idempotency-Key: keyB`, recovering the authoritative transfer ($28.50, Completed). The checking balance is exactly $943.00 ($1,000 baseline with two $28.50 payments), proving exactly one financial effect.
  2. *Outbox Claim Interruption, Lease Reclamation & Fencing:* Prior to Payment B, Payment A's outbox event is drained so Payment B is the sole candidate. Worker 1 claims Payment B (`OutboxMessageClaimer.ClaimNextAsync`), persisting `Status = Processing`, `LeaseToken = leaseToken1`, and `RetryCount = 1` in PostgreSQL. Interruption is simulated by expiring the lease in PostgreSQL. Worker 2 claims the expired message (`Status = Processing`, `LeaseToken = leaseToken2`, `RetryCount = 2`). Stale Worker 1 attempts completion with `leaseToken1`, which is rejected (`MarkProcessedAsync` returns `false` via the conditional `WHERE lease_token = @leaseToken` predicate). Active Worker 2 succeeds, dispatches to RabbitMQ, and marks the message processed.
  3. *Observable Duplicate Delivery Absorption:* Connected `ConsumerDeliveryProbe : IConsumeObserver` to the MassTransit bus configurator (`rabbit.ConnectConsumeObserver(probe)`). Delivery 1 completes, creating 1 durable `TransferAuditReceipt`. An identical integration event (same `MessageId` and `CorrelationId`) is re-published to RabbitMQ. The test awaits observable confirmation (`probe.ConsumeCount >= 2`) within a bounded 15s deadline instead of a sleep. `DurableInbox` detects the duplicate via `(ConsumerName, MessageId)`, leaving `TransferAuditReceipt` count at exactly 1, `InboxMessages.status = Completed`, and `attempt_count = 1`.
  4. *Hardened Demo Runner (`scripts/run-payment-reliability-demo.sh`):* Executes both `PaymentReliabilityDemonstrationTests` and `OutboxMessageClaimerTests.should_reject_completion_from_old_lease_owner` via `dotnet test --filter`. Verifies exit code 0 and `PASSED_COUNT >= 2` (failing immediately if 0 tests run), and outputs an evidence summary mapping each guarantee to its exact testing boundary.
  5. *Model-Independent Investigation Endpoint:* Implemented `GET /api/v1/investigations/transfers/{transferId}/evidence` (`InvestigationsController.cs`, `TransferInvestigator.cs`) protected by `[Authorize(Policy = "AdminOnly")]`. Queries `IInvestigationEvidenceReader` to aggregate 5 deterministic observation tools (`Payment`, `Delivery`, `Journal`, `Idempotency`, `RiskAssessment`). Computes a structured deterministic summary, checks operation-local debit/credit equality, recommends operator checks (`inspect_worker`, `inspect_broker`, `manual_review`, or `none`), and enumerates 5 core financial invariants without calling any LLM.
- **Verification:**
  - `./scripts/run-payment-reliability-demo.sh` -> 2 passed in 14.99s.
  - Backend Unit Tests: 189 passed, 0 failed.
  - Backend Integration Tests: 238 passed, 0 failed.
  - Frontend Build: `npm --prefix frontend run build` -> Clean (0 errors).
  - Playwright Browser Tests: `npm --prefix frontend test` -> 37 passed, 0 failed.
  - Deployment Script: `bash deploy/azure/deploy-azure-demo.sh --dry-run` and `--check-prereqs` verified.
- **Interview Takeaway:** "A reliability demonstration is only as credible as what it actually verifies. If you claim recovery from a lost response, the client must truly receive nothing before reconciling. If you claim lease fencing, the test must simulate lease expiry and verify that a stale worker's completion is rejected. If you claim deduplication, you must observe the duplicate entering the consumer pipeline rather than relying on arbitrary sleeps."

---

### Challenge 23: "Lavender Flow" Glassmorphism Redesign, Truthful State Visualization, and Accessibility Test Alignment
- **Observed Problem:** Following the completion of the local MVP, the user interface required visual elevation to match modern fintech portfolio standards (specifically "Lavender Flow" Option 03: frosted glassmorphism, fluid pastel lavender/periwinkle gradients, horizontal glass navigation). However, implementing rich glassmorphism and decorative motion in a financial engineering portfolio introduces three distinct technical risks:
  1. *Contrast & legibility risks:* Frosted glass backgrounds (`backdrop-filter: blur(18px)`) layered over shifting gradients often fail WCAG contrast requirements if text colors are too soft or translucent.
  2. *Deceptive UI telemetry:* Animated money transfer graphics often display looping or optimistic success states that do not reflect actual distributed system states (e.g., claiming money is transferred while the network call is still uncertain).
  3. *Accessibility and test harness regression:* Introducing horizontal glass tabs, sub-navigation pills, and custom toggles can easily alter DOM accessible roles and accessible names, breaking existing end-to-end integration tests that rely on strict Playwright locators (`getByRole('button', { name: '...', exact: true })`).
- **Chosen Solution & Trade-off:**
  1. *Lavender Flow Design System & Token Architecture:* Defined a cohesive token hierarchy in `frontend/src/index.css` using `--lavender-bg-*`, `--lavender-surface-*`, `--plum-text-*`, and `--violet-action-*`. Applied deep plum text (`#231942`, `#362958`) intended to improve legibility against frosted glass (`rgba(255, 255, 255, 0.72)`). The original universal 8.5:1 claim was not measured and is withdrawn; see the scoped refinement measurements. Added `@supports not (backdrop-filter: blur(1px))` fallbacks for older browser runtimes.
  2. *Truthful Payment Transfer Visualization (`PaymentTransferGraphic.tsx`):* Designed an interactive transfer graphic strictly driven by the real payment submission state machine (`idle`, `submitting`, `uncertain`, `completed`, `rejected`, `unavailable_risk`). The component communicates exact backend truths: "Submitting to ledger..." with an indeterminate pulse, "Checking payment status..." with an amber recovery glow, and "Server-confirmed commit" with an emerald checkmark, reinforcing the transactional outbox and exact-idempotency guarantees.
  3. *Interactive Architecture Map & Accessible 7-Question FAQ (`ArchitectureDiagram.tsx`, `FaqSection.tsx`):* Provided an interactive visual architecture map explicitly distinguishing synchronous settlement (Browser -> API -> PostgreSQL) from asynchronous event delivery (Outbox -> RabbitMQ -> Worker -> Inbox -> Receipt). Explicitly labeled the advisory ML node as frozen/calibrated and Azure infrastructure as "Design only (undeployed local verification)", disclosing that animated flow is illustrative rather than live broker telemetry. Implemented an accessible FAQ accordion addressing the 7 core interviewer questions (fictional money, problem solved, lost-response recovery, fail-open advisory scoring, LLM evidence boundaries, demo session lifetimes, and Azure deployment status).
  4. *Playwright Locator Alignment:* Maintained native `<button>` semantic elements for horizontal navigation tabs rather than custom `role="tab"` attributes (which change the element role in Playwright's accessibility tree and break `getByRole('button')`). Preserved exact text content without conflicting `aria-label` overrides on primary actions like "Start Fresh". Ensured single-action destination mapping to prevent strict-mode ambiguity errors.
  5. *Motion Accessibility:* Built a global continuous motion toggle in the sub-navigation that sets `data-motion="paused"`, stopping decorative floating orbs. Combined this with `@media (prefers-reduced-motion: reduce)` media queries so users with vestibular motion sensitivities have animations paused by default.
- **Verification:**
  - Frontend Build: `npm --prefix frontend run build` -> Clean (0 errors, 0 warnings).
  - Playwright Browser Tests: `npm --prefix frontend test` -> 39 passed (37 core demo tests + 2 screenshot tests), 0 failed.
  - Backend Unit Tests: `dotnet test tests/Banking.UnitTests` -> 189 passed, 0 failed.
  - Screenshots & Recordings captured at Desktop (1440x900) and Mobile (390x844) with zero horizontal document overflow (`scrollWidth <= innerWidth`).
- **Interview Takeaway:** "A polished UI must never sacrifice architectural truth or accessibility. In a financial application, loading and transfer animations must strictly mirror backend commit states, glassmorphic themes must enforce dark WCAG contrast tokens, and navigation elements should retain native HTML semantics so assistive technologies and automated test harnesses remain fully deterministic."

### Challenge 24: Lavender composition, observable outcomes, and scoped visual evidence

The first Lavender pass changed colors but kept Home's full forms and an overfull one-row header. Rebuilding the page around account selection, contextual help, recent activity and compact actions made the selected composition concrete. Forms now have their own Payments workspace; secondary destinations use native disclosures with keyboard focus return.

A loading animation is also an API contract. Removing the invented 50% value was only part of the correction: deposit notices, prior receipts and late assessment reads also had to stop driving a new transfer's success. Historical receipts now require an actual transfer read, while a current-intent flag/epoch guard separates them from a fresh request. Recovery keys remain owned by the existing service, and unavailable advisory data remains separate from completed money movement.

Document overflow alone missed the original clipped header; viewport bounds and center hit-target assertions caught the distinction. Real mobile grid failures were fixed rather than hidden. Inspecting screenshots additionally exposed narrow account-name truncation and expanded JSON/empty-state layout problems. The final full suite passed 49 tests (46 functional, three capture cases); final Admin presentation and direct-host cleanup were verified separately, with three capture reruns passing.

Contrast must be measured over the rendered surface. Fourteen representative composited text/control samples measured 5.29:1–17.80:1, so the previous universal 8.5:1 statement was false and was withdrawn. Sampling, screenshot capture, browser assertions, and live API checks answer different questions; none establishes full WCAG conformance or Azure operation. The current preview is local Vite on 5173 with the existing portfolio API on 5088; no cloud spending, installs, publishing or commits were needed.
