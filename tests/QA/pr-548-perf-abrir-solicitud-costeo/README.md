# Verificación QA — PR #548: abrir solicitud de ~43 s a ~2,6 s

**Fecha:** 2026-12-15
**PR:** [#548](https://github.com/InnovacionIA-proyectos/NEXO/pull/548) · **Merge commit:** `fb71b3e0ea79a7885cc0989a904c2394a2b0ab9e`
**Sin issue propia**: PR de rendimiento directo de dguerraBSSL, medido con Jaeger/Prometheus en QA a lo largo de tres rondas (ver descripción completa de la PR).

## Qué arregla

`GET /api/solicitudes/{id}` (abrir una solicitud en Mesa de Costeo) se cortaba a los 30s en solicitudes grandes (hasta ~700 consultas en serie a DWSice). El #542 (ya en `main`/`QA`) agrupó el piso por clave y las históricas por lotes; este PR cubre lo que seguía sin agrupar:

- **Una sola consulta a DWSice por ruta** (antes hasta 2 por combinación origen-destino-vehículo): `clsPropuestaTarifaAdapter` ahora trae todas las configuraciones de la ruta de una vez y filtra el vehículo en memoria (sin distinguir mayúsculas/espacios, igual que el `WHERE` de SQL Server).
- **Caché de filas SICE-TAC**: de 5 min a 1 h (la clave lleva el período, un período nuevo no reusa filas viejas).
- **Caché de consulta en curso, no solo de resultado** (patrón single-flight con `Lazy<Task<>>` + lock): varias combinaciones de la misma ruta en paralelo ya no disparan la misma consulta a DWSice varias veces (medido en QA: de 356 consultas para 161 rutas a 1 por ruta). Una consulta que falla se saca de la caché para que la siguiente la reintente.
- **Un turno por ruta, no por combinación** (`clsObtenerCosteoQuery.PisosVigentesAsync`): agrupa las combinaciones por ruta y cada turno del semáforo (ahora 4, antes 8 — 8 saturaba DWSice, medido: de ~90ms a ~410ms por consulta) procesa todas las de una ruta en serie, para que una ruta lenta no bloquee 4 turnos con la misma ruta.
- **El piso de la Mesa se busca por código DANE de los municipios de la línea** cuando están disponibles (antes resolvía por nombre exacto y cuando el nombre era ambiguo caía a un `LIKE` que podía traer el piso de otra ruta) — alinea la Mesa con lo que ya hacía la propuesta automática. El asistente (`consultar_piso_sicetac`) no cambia aquí: sigue por nombre (eso lo cubre la PR #554, pendiente).

Resultados medidos en QA (Jaeger/Prometheus, según la propia PR): primera apertura de una solicitud de 461 líneas / 161 rutas bajó de ~43s a ~2,6s; con caché tibia, de ~19s promedio (con cancelaciones por timeout) a ~0,22s.

## Código revisado

- `clsPropuestaTarifaAdapter.FilasSiceCacheadasAsync`/`LeerFilasSiceAsync`: single-flight cache con `Lazy<Task<>>`, conexión propia por consulta (no depende del token de quien la pidió), evicción solo si la tarea realmente falló.
- `clsObtenerCosteoQuery.PisosVigentesAsync`/`ConsultarRutaAsync`: agrupación por ruta (DANE si está, si no por texto) y procesamiento en serie dentro del turno.
- `IPropuestaTarifaPort.PisoSicetacVigenteAsync` e `ITarifasCosteoPort.PisoVigenteAsync`: nuevos parámetros opcionales `origenDane`/`destinoDane`.
- Verifiqué, antes de fusionar, que la firma nueva es exactamente la que espera la PR #554 (todavía sin fusionar, parte de un #548 anterior) — compilan juntas sin ajustes cuando se fusione #554 después.

## Pruebas

- `dotnet build Nexo.Clean.sln -c Release`: **0 errores**.
- `Nexo.Domain.Tests`: **268/268** (sin cambios, esta PR no toca Domain).
- `Nexo.Application.Tests`: **1861/1861** (antes 1846; +15 nuevas: `clsObtenerCosteoPisoPorDaneTests`, `clsObtenerCosteoPisoPorRutaTests` — turnos por ruta, ruta lenta no bloquea las demás, cancelación, fallo).
- `Nexo.Api.Tests` contra la base real de CI: **1404/1404 correctas, 0 con error, 28 omitidas** (13 m 38 s — más lento que corridas previas por la menor concurrencia a DWSice, esperado). Las 4 omitidas de más (vs. 24 de base) son `clsSicetacUnaConsultaPorRutaTests` completas, omitidas por una limitación conocida del entorno de CI ("el usuario de pruebas no puede crear bases de datos", no relacionado con el comportamiento de la PR).
- Nota: la primera corrida de este test run se interrumpió tras ~16 minutos sin terminar (mucho más lenta que lo esperado) y se relanzó desde cero; la segunda corrida sí completó en 13m38s con el resultado de arriba.

## Pendiente (explícito en la propia PR, fuera de esta verificación)

- Confirmar en QA desplegado que el piso de la Mesa coincide con el de la propuesta automática en rutas con ciudades homónimas, y que una ruta sin municipios asignados sigue mostrando piso como antes.
- Decidir con negocio si 1h de caché de SICE-TAC es aceptable o hay que bajarla (15-30 min conservaría casi toda la ganancia).
- Confirmar que los 2,6s de primera apertura se sostienen en las próximas recargas horarias de QA (una sola medición en frío hasta ahora, según la propia PR).
