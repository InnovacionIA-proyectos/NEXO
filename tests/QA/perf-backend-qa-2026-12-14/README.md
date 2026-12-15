# Prueba de rendimiento (respuesta, carga y estrés) — backend QA desplegado

**Fecha:** 2026-12-14
**Ambiente:** QA desplegado, `http://nexo-backend.cluster.ebs.local`
**Motivo:** el backend tuvo un rendimiento regular recientemente y se le hizo un ajuste (PR [#542](https://github.com/InnovacionIA-proyectos/NEXO/pull/542): batching de pisos/históricas en el costeo de Mesa, issue [#541](https://github.com/InnovacionIA-proyectos/NEXO/issues/541)). Esta prueba mide tiempo de respuesta por petición y comportamiento bajo carga para verificar ese ajuste, y de paso revisar el resto de endpoints pedidos.

## Método

- Script real: [`load-test-nexo-qa.ps1`](load-test-nexo-qa.ps1).
- Autenticación: header `X-Portal-clsUsuario-Id: 10130`, resuelto en solo lectura contra `dbo.tblSAPUsuariosApp` (IdentidadPortal) para el usuario de pruebas `bquintero` (rol de portal `AdminTarifasNEXO` → rol NEXO `AdminTarifas`, con acceso a los 4 endpoints pedidos). NEXO no tiene login usuario/contraseña propio: confía en el id que resuelve el portal.
- Todos los endpoints probados son `GET` de solo lectura: **no se creó ni modificó ningún dato**, así que no aplica limpieza posterior.
- Por cada endpoint: 15 peticiones secuenciales (tiempo de respuesta puro, una a la vez) + 15 peticiones concurrentes lanzadas a la vez vía `RunspacePool` (carga/estrés), midiendo min/avg/p50/p95/max y errores.
- IDs de solicitud usados para `GET /api/solicitudes/{id}` tomados de datos reales existentes en QA vía `GET /api/solicitudes` (bandeja), sin crear nada: uno chico (22 líneas) y el más grande disponible en ese momento (439 líneas, cliente Sodimac) para estresar el camino de costeo que tocó el ajuste de Mesa.

## Resultados

| Endpoint | Secuencial min/avg/p50/p95/max (ms) | Errores | Concurrente (15x) wall / min/avg/p50/p95/max (ms) | Errores |
|---|---|---|---|---|
| `GET /api/biblioteca-sicetac?top=50` | 1794 / 2318.8 / 2325.6 / 2882.7 / 2882.7 | 0 | 25927.2 / 3364.2 / 14324.6 / 13883.3 / 25925.1 / 25925.1 | 0 |
| `GET /api/biblioteca-sicetac/filtros` | 25.6 / 43.1 / 39.2 / 69.4 / 69.4 | 0 | 101.5 / 23.7 / 54 / 52.3 / 99.3 / 99.3 | 0 |
| `GET /api/solicitudes/{id}` (22 líneas) | 59.7 / 86.1 / 87.6 / 111.1 / 111.1 | 0 | 283 / 45.5 / 150.4 / 143.4 / 280.7 / 280.7 | 0 |
| `GET /api/solicitudes/{id}` (439 líneas) | 509.6 / 669.8 / 624 / 1004.3 / 1004.3 | 0 | 2374.5 / 221.8 / 1102.3 / 1021.7 / 2393 / 2393 | 0 |
| `GET /api/servicios-conexos?pageSize=50` | 80.8 / 116.4 / 87.8 / 292.9 / 292.9 | 0 | 654.8 / 101 / 357.5 / 318.4 / 652.7 / 652.7 | 0 |
| `GET /api/planes-cargue?pageSize=50` | 126 / 158.8 / 148.3 / 253.2 / 253.2 | 0 | 1643.7 / 160.9 / 867.1 / 872.8 / 1645.9 / 1645.9 | 0 |

**0 errores en las 180 peticiones** (90 secuenciales + 90 concurrentes) a lo largo de toda la prueba. No hubo 5xx ni timeouts.

## Análisis

- **El ajuste de costeo/Mesa se verifica positivo.** `GET /api/solicitudes/{id}` para un pliego grande (439 líneas, el más grande disponible en QA ahora) responde en ~510ms–1s en secuencial y no colapsa bajo 15 peticiones simultáneas (p95 ~2.4s, sin errores). Antes del batching de pisos/históricas (PR #542) este endpoint consultaba la BD una vez por línea; con 439 líneas el tiempo habría escalado mucho más. El comparativo chico-vs-grande (22 vs 439 líneas) muestra crecimiento sub-lineal, consistente con el batching.
- **`GET /api/biblioteca-sicetac` (matriz SICE-TAC) es el punto débil real del backend**, no el costeo: ya es lento en secuencial (~1.8–2.9s, porque lee en vivo el Data Warehouse `DWSice.dbo.tblRutasSicetac` sin caché) y se degrada fuertemente bajo concurrencia (wall 25.9s para 15 peticiones simultáneas, con una petición individual tardando hasta 25.9s). Esto es anterior y ajeno al ajuste de Mesa de PR #542 — es un cuello de botella distinto (consulta en vivo a un DW externo, con rate limiting de "listados pesados" aplicado). Si el rendimiento "regular" que mencionas incluía esta pantalla, el ajuste de PR #542 no lo cubre y valdría la pena tratarlo aparte.
- El resto de endpoints (`filtros`, `servicios-conexos`, `planes-cargue`) responden con holgura incluso bajo las 15 peticiones concurrentes (todos bajo ~1.7s de wall time, sin errores).

## Pendiente / fuera de alcance de esta prueba

- No se hizo una prueba de estrés sostenida (volumen creciente, horas) ni con más de 15 peticiones simultáneas — se siguió el alcance pedido (15 peticiones). Si se quiere medir el punto de quiebre real (cuántas peticiones concurrentes soporta antes de errores/timeouts), habría que escalar el número de peticiones concurrentes por encima de 15.
- El cuello de botella de `biblioteca-sicetac` (DW en vivo) no se investigó a fondo (no se revisó plan de ejecución SQL ni se consultó si ya tiene un caché planeado) — se deja solo documentado como hallazgo.
