# Verificación QA — PR #554: el piso SICE-TAC no se busca por «contiene» cuando el nombre es ambiguo

**Fecha:** 2026-12-15
**Issue:** [#553](https://github.com/InnovacionIA-proyectos/NEXO/issues/553) (S9-HU-19.13)
**PR:** [#554](https://github.com/InnovacionIA-proyectos/NEXO/pull/554) · **Merge commit:** `9436ee374755e4bf0d92946af8ade53b0e69552c`

## Nota sobre la rama

La rama de esta PR partía de la del #548 (incluía sus commits). Entre la verificación anterior y esta, dguerraBSSL ya fusionó el #548 a `QA` (ver `tests/QA/pr-548-perf-abrir-solicitud-costeo/`). Se verificó y fusionó esta #554 **después**, usando `git merge-tree` contra el `QA` ya actualizado — no se repitió el contenido de #548, solo lo propio de #554.

**Verificación extra hecha antes de fusionar #548:** confirmé con `git merge-tree` encadenado que #548 → #554 → #555 fusionan sin conflictos textuales ni de firma (en particular, la firma de `PisoSicetacVigenteAsync` que deja #548 con `origenDane`/`destinoDane` opcionales al final coincide exactamente con cómo la llama #554 en `clsHerramientasDeTarifas`). Al revisar el diff real de #554 contra el QA ya con #548+#550+#551+#552, también confirmé que el merge resolvió bien la línea `var hoy = clsFechaColombia.InicioDeHoy(...)` (el fix de zona horaria de la #550): aunque la rama de #554 trae la versión vieja (`_clock.GetUtcNow().Date`, por partir de un #548 anterior a esos merges), el merge de 3 vías la dejó como la de QA, sin regresión.

## Qué arregla

Después del #548, el piso SICE-TAC de una línea con municipio ya se busca por código DANE exacto. Dos caminos seguían sin eso:

- **El asistente** (`consultar_piso_sicetac`): solo recibe nombres de ciudad. Si el nombre es de varios municipios (ambiguo, ej. "VALLE" = dos municipios de Ecuador con códigos distintos), el código viejo caía a un `LIKE '%origen%-%destino%'` que podía traer el piso de **otra ruta real pero equivocada**, sin avisar.
- **Líneas sin municipio asignado en la ruta**, en la propuesta automática y en el GET de costeo.

## Código revisado

- `clsMunicipioDeLinea.EsAmbiguo`: nueva función, ¿el nombre resuelve a más de un municipio con códigos DANE distintos?
- `clsPropuestaTarifaAdapter.PrepararConsultaSiceAsync`: si no hay los dos códigos DANE y alguno de los dos nombres es ambiguo, **no busca por texto y devuelve sin piso** (antes caía al `LIKE`). Un nombre que no está en el catálogo (ruta vieja que no es un municipio) sigue por texto, sin cambio.
- `clsTarifarioSapAdapter`: misma protección aplicada a la búsqueda de tarifa de plaza SAP por zona.
- `clsHerramientasDeTarifas.clsConsultarPisoSicetacHerramienta`: ahora acepta `origenDane`/`destinoDane` opcionales (del `buscar_ciudades_dane` que el asistente ya tenía). Con nombre ambiguo y sin código, responde "sin datos" con el motivo y lista los municipios candidatos, en vez de inventar un piso.

## Pruebas

- `dotnet build Nexo.Clean.sln -c Release`: **0 errores**.
- `Nexo.Domain.Tests`: **268/268** (sin cambios, esta PR no toca Domain).
- `Nexo.Application.Tests`: **1869/1869** (antes 1861; +8 nuevas: `clsHerramientasDelAsistenteTests`/`clsResumenDeHerramientasTests` ampliados, `clsMunicipioDeLineaTests.EsAmbiguo`).
- `Nexo.Api.Tests` contra la base real de CI: **1404/1404 correctas, 0 con error, 31 omitidas** (13 m 42 s). Las 3 omitidas de más (vs. 28 tras #548) son `clsSicetacNombreAmbiguoTests` completas (asistente con código, con nombre único, con nombre ambiguo sin código), omitidas por la misma limitación conocida del entorno de CI ("el usuario de pruebas no puede crear bases de datos"), no por un fallo.

## Pendiente (explícito en la propia issue, fuera de esta verificación)

- Confirmar en QA desplegado que, al preguntarle al asistente el piso de una ruta con destino de nombre ambiguo, responde que hay varios municipios en vez de un valor; y que una ruta de nombres únicos (ej. Barranquilla → Medellín) responde el mismo piso que antes.
- Pregunta abierta de la propia issue (no resuelta aquí, queda para conversar aparte): si el front no lee `pisoSicetac` del `GET /api/solicitudes/{id}` (solo lee `avisoSicetac`), podría quitarse ese campo para ahorrar las consultas a DWSice al abrir una solicitud — requeriría acuerdo con quien lleva el #548 y no se tocó en esta PR.
