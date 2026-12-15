# Verificación QA — PR #555: menos consultas al DW en la biblioteca SICE-TAC

**Fecha:** 2026-12-15
**PR:** [#555](https://github.com/InnovacionIA-proyectos/NEXO/pull/555) · **Merge commit:** `8bb5bd70dc591001d69b00f62c68b63823d50f5a`
**Sin issue propia**: PR de rendimiento directo, relevante además porque `GET /api/biblioteca-sicetac` fue el endpoint más lento detectado en la prueba de rendimiento de 2026-12-14 (`tests/QA/perf-backend-qa-2026-12-14/`).

## Qué arregla

`GET /api/biblioteca-sicetac` y `/periodos`:

- **Periodos:** antes hacía un `DISTINCT` sobre toda la tabla; ahora arma la lista con hasta 12 `MAX(PERIODO)` sucesivos (cada uno usa el índice). Misma lista, menos costo.
- **Caché de 15 min** para búsquedas sin texto libre (`q`): la clave es un record con todos los filtros, página y tamaño. Las búsquedas con `q` (`LIKE`) nunca se cachean, para no llenar memoria con textos que no se repiten.
- **Total sin consulta extra** cuando la página no se llena: si `candidatos.Count < page*top`, ese es el total; solo cuando el `TOP` se llena hace el `CountAsync` aparte.
- No cambia ninguna respuesta ni el orden de los resultados.

## Hallazgo durante la verificación (bug real, no introducido por esta PR, encontrado por sus propios tests nuevos)

La primera corrida de `clsBibliotecaSicetacConsultasTests` (nuevos tests de esta PR, contra DWSice real) falló:

1. `Si_la_pagina_no_se_llena...`: el test elegía "la primera ruta por Id" del período más reciente, asumiendo que tenía menos de 200 filas — en los datos reales de hoy esa ruta ya creció a 200+.
2. `Si_la_pagina_se_llena...`: comparaba página 1 (top 10) vs. página 2 (top 10) de la misma ruta y encontró **ids repetidos entre páginas**. Causa real: el `ORDER BY` de `clsBibliotecaSicetacAdapter` (`NombreRuta, Configuracion, NombreUnidadTransporte`) no tenía desempate único; para una ruta con muchas filas empatadas en esos tres campos, SQL Server podía devolver el orden de los empates distinto en dos consultas separadas (cada página es un round-trip aparte), repitiendo o saltando filas. Confirmé que es reproducible (corrido 2 veces aisladas, mismo resultado, con más ids repetidos en la segunda).

Este bug de paginación **ya existía antes de esta PR** (el `ORDER BY` no se tocó en el diff original), pero sus tests nuevos lo expusieron por primera vez contra una ruta real que creció. Comenté el hallazgo en la PR (ver [comentario](https://github.com/InnovacionIA-proyectos/NEXO/pull/555#issuecomment-7738818655)). El autor corrigió ambas cosas:

- `ORDER BY ... .ThenBy(r => r.Id)` para desempate determinista.
- `UnaRuta` (helper de test) ahora elige una ruta por conteo real de filas (11-199) en vez de "la primera por Id", y la prueba de dos páginas ahora compara contra la lista completa sin paginar en vez de solo verificar "sin intersección".

Con el fix, las 4 pruebas de `clsBibliotecaSicetacConsultasTests` pasan, incluidas las dos que antes fallaban.

## Pruebas

- `dotnet build Nexo.Clean.sln -c Release`: **0 errores**.
- `Nexo.Domain.Tests`: **268/268** (sin cambios).
- `Nexo.Application.Tests`: **1869/1869** (sin nuevas; esta PR solo agrega tests de Api contra DWSice real).
- `Nexo.Api.Tests` contra la base real de CI: **1408/1408 correctas, 0 con error, 31 omitidas** (14 m 12 s). Mismo conteo de omitidas que tras #554 (misma limitación conocida de infraestructura).
- Nota: hubo una corrida intermedia que falló en bloque (1089 errores) por un corte de red/VPN hacia la base real (`10.10.40.85:1433` no respondía); no relacionado con el código, se resolvió solo y se confirmó con `Test-NetConnection` antes de relanzar.

## Pendiente

- La observación de `@scalderon-bs` en la propia PR sobre un posible índice nuevo en DWSice (`IDX_tblRutasSicetac_Ruta (PERIODO, ORIGEN, DESTINO, CONDICIONCARGA)`) queda explícitamente fuera de esta PR — es una recomendación a evaluar aparte, revisando el plan de ejecución antes/después.
