# Verificación QA — PR #463: observabilidad en NEXO (API, Cubicador y worker)

Sin issue asociada (mejora de infraestructura/monitoreo).

## Qué cambia

Conecta `nexo-api`, `cubicador-api` y `cubicador-worker` al servidor central de monitoreo (`10.10.40.252`:
Alloy → Prometheus, Loki, Jaeger, Grafana) por OTLP. Sin `OTEL_EXPORTER_OTLP_ENDPOINT` ningún servicio exporta
nada y se comporta igual que antes (interruptor por variable de entorno).

- **nexo-api:** `clsObservabilidad.cs` — un decorador en DI envuelve cada `ICommandHandler`/`IQueryHandler` ya
  registrado para abrir un tramo por caso de uso, sin tocar los handlers. `UseResumenDePeticion` deja una línea
  de log por petición (método, ruta, código, duración, usuario, rol, id de traza), registrada ANTES del
  middleware de errores para ver el código final también cuando hubo excepción. `clsSinSondeos` descarta (vía
  `ParentBasedSampler`) solo las trazas que arrancan en una llamada saliente sin padre (sondeos del outbox de
  MassTransit y servicios en segundo plano); una llamada SQL/HTTP dentro de una petición real hereda la decisión
  del padre y sí se traza.
- **Cubicador (Python):** `infrastructure/observabilidad.py` — mismo patrón (`sin_sondeos`, `ParentBased`), más
  métricas por mensaje (`cubicador.mensajes`, `cubicador.mensaje.duracion`) y el latido `cubicador.activo`. La
  traza cruza RabbitMQ a mano con la cabecera AMQP `MT-Activity-Id` (MassTransit no usa `traceparent` W3C del
  lado de NEXO).
- Documentación (`DOKPLOY.md` sección 6, `.env.dokploy`) consistente con el código: mismas variables, mismos
  puertos (4317 gRPC para nexo-api, 4318 HTTP para el Cubicador).

## Verificación hecha

1. **Código real leído**: `clsObservabilidad.cs`, `clsProgram.cs` (orden del middleware, registro después de
   todos los `Add*UseCases`), `observabilidad.py`, `rabbitmq.py`, `worker/main.py`, `api/main.py` — consistentes
   con la descripción de la PR y con `DOKPLOY.md`.
2. **Compilación real** (worktree aparte, `dotnet build Nexo.Clean.sln -c Release`): sin errores.
3. **Tests reales corridos contra la base real de QA** (`dbInformesAutomatizados_Pruebas`, esquema `db_NEXO`) —
   la PR aclaraba que no había podido correr estas suites por bloqueo de red local; se corrieron aquí completas:
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: 1419/1419.
   - `Nexo.Api.Tests` completa (incluye `clsObservabilidadTests`): **1221 superadas, 22 omitidas (SICE-TAC/
     Cubicador local, esperado sin esos servicios arriba), 0 fallidas.**
4. **`pytest` del Cubicador** (venv aparte, `pip install -r requirements.txt` sin problema de red esta vez):
   **430 superadas, 1 omitida, 0 fallidas** (incluye `test_observabilidad.py`).
5. **Rebase sobre `main`/`QA`**: confirmado que ningún archivo de esta PR choca con cambios recientes de
   vigencia de plaza (#459/#462) o separación de columnas (#460).

## Resultado

Compila, toda la suite real pasa (incluida la que el autor no pudo correr localmente), y el diseño del sampler
(`clsSinSondeos`/`sin_sondeos`, parent-based) evita tapar las peticiones reales en Jaeger sin perder trazas de
negocio. Cambio aditivo y apagado por defecto (sin la variable de entorno, comportamiento idéntico al actual).

**Veredicto: apto para mergear a QA.**
