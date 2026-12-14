# Verificación QA — PR #550, #551 y #552 (issue #549, Partes A, B y C)

**Fecha:** 2026-12-14
**Issue:** [#549](https://github.com/InnovacionIA-proyectos/NEXO/issues/549) — "Lo que vence hoy sigue vigente, el diccionario del cliente manda al guardar y la fuente se respeta al editar el flete". Tres partes pequeñas e independientes, cada una con su propio PR.

## PR #550 — Parte A: lo que vence hoy sigue vigente todo el día en hora de Colombia

- **PR:** [#550](https://github.com/InnovacionIA-proyectos/NEXO/pull/550) · **Merge commit:** `cf685f376116eb5cbf8f3999e5ab4908a10db85e`
- **Qué arregla:** la Bandeja marcaba como "Vencida" desde el inicio del día una solicitud cuya Fecha Límite era hoy (comparaba instante exacto, no día calendario); y varias comparaciones de vigencia (tarifas de plaza SAP, propuesta, históricas sugeridas, validaciones de cotización, cumplimiento SLA) usaban "hoy" en UTC en vez de hora de Colombia, por lo que entre las 7 p.m. y la medianoche de Colombia una tarifa vigente ya se trataba como vencida.
- **Código revisado:** nueva regla centralizada `clsFechaColombia.SigueVigente`/`InicioDeHoy`; `clsObtenerBandejaQuery.Vigente` usa `SigueVigente`; `clsAgregarLineaCotizacionCommand`, `clsMarcarResultadoCommand`, `clsPropuestaTarifaAdapter`, `clsTarifarioSapAdapter` migrados de `GetUtcNow().Date`/`UtcDateTime` a `clsFechaColombia`; `clsMetricasAdapter` (cumplimiento SLA) ahora compara por día de Colombia, con una entrega el mismo día de la Fecha Límite contando como a tiempo. `CONTRATO.md` actualizado.
- **Pruebas:** `clsFechaColombiaTests` (13 nuevas, relojes fijos 00:01/12:00/19:01/23:59 de Colombia y 00:01 del día siguiente), `clsBandejaVigenciaYResultadoTests` ampliado (vigente/vencida/no_aplica por día, Fecha Límite con hora, roles), `clsVigenciaHistoricaTests` ampliado.

## PR #551 — Parte B: al guardar, el diccionario del cliente va antes que los alias

- **PR:** [#551](https://github.com/InnovacionIA-proyectos/NEXO/pull/551) · **Merge commit:** `4bbb4dca9c94d9ff460a51af2e9bd91f62949a66`
- **Qué arregla:** la vista previa (`normalizar-valores`) ya traducía vehículo/carrocería con el diccionario del cliente antes que los alias generales, pero el guardado real (`captura-solicitudes`, `resolver-catalogos`, cambiar vehículo) no lo hacía — podía crear una configuración en cuarentena aunque la vista previa mostrara el término resuelto, o guardar un vehículo distinto al que mostró la vista previa.
- **Código revisado:** nueva clase `clsTraduccionDelCliente` (único lugar que traduce vehículo/carrocería con el diccionario del cliente), usada por los tres caminos de guardado y por `normalizar-valores`, en el orden diccionario del cliente → alias generales → catálogo oficial. `resolver-catalogos` ahora recibe `clienteId` opcional por query. Un término del cliente que apunta a un vehículo inactivo se ignora y sigue con alias/catálogo. `CONTRATO.md` y `NEXO-CONTRATO-INTEGRACION-COTIFLY.md` actualizados.
- **Pruebas:** `clsTraduccionDelClienteTests` (5 nuevas), `clsResolverCatalogosDiccionarioClienteTests` (7 nuevas: término solo del cliente, cliente vs. alias general, solo alias, otro cliente, sin cliente, vehículo inactivo, carrocería), `clsCambiarVehiculoLineaCommandTests` ampliado.

## PR #552 — Parte C: al editar un flete, se conserva la fuente si el valor es el de una tarjeta

- **PR:** [#552](https://github.com/InnovacionIA-proyectos/NEXO/pull/552) · **Merge commit:** `11e4730812318b494162f22a52b00b0da8e28672`
- **Qué arregla:** editar un flete en la Mesa siempre dejaba la fuente en "Manual", aunque la persona hubiera vuelto a elegir la misma tarjeta de la propuesta (SICE-TAC, Tarifario o Histórica) con el mismo valor.
- **Código revisado:** `PUT` de editar flete acepta `fuente` opcional (`sicetac`, `tarifario`, `historica`, `manual`); nueva clase `clsFuenteDelFleteEditado.CoincideConLaPropuesta` compara el valor exacto contra el candidato de la propuesta actual de la línea (sicetac = piso, tarifario = plaza no vencida, historica = histórico SAP o histórica sugerida vigente); si no coincide, no es error, queda Manual. Auditoría `editar_flete` registra la fuente que de verdad quedó. `CONTRATO.md` actualizado.
- **Pruebas:** `clsEditarLineaCotizacionCommandTests` ampliado con ~15 casos nuevos: coincidencia exacta por cada fuente, valor distinto, tarjeta ausente en la propuesta, plaza vencida, las dos clases de histórica, regla Solo SICE-TAC, piso, auditoría con fuente final.

## Verificación combinada (las tres fusionadas en un solo worktree de prueba)

Las tres PR son independientes entre sí (branch-wise: ninguna es ancestro de otra) y se combinaron limpias sin conflictos vía `git merge-tree` encadenado sobre `origin/QA`.

- `dotnet build Nexo.Clean.sln -c Release`: **0 errores**.
- `Nexo.Domain.Tests`: **268/268** (antes 255; +13 de `clsFechaColombiaTests`).
- `Nexo.Application.Tests`: **1846/1846** (antes 1799; +47 de las tres PR).
- `Nexo.Api.Tests` contra la base real de CI (`dbInformesAutomatizados_Pruebas`, schema `db_NEXO`): **1404/1404 correctas, 0 con error, 24 omitidas** (3 m 44 s) — mismo conteo de omitidas de siempre, 0 fallos en todo el `.trx`.
- Spot-check en el `.trx` de los tests clave de las tres partes (`clsVigenciaHistoricaTests`, `clsBandejaPendientesYResultadoTests`, `clsAplicarMapeoApiTests` diccionario del cliente, `clsCotizacionesMesaCosteoTests` fuente del flete): todos `Passed`.

No se creó ni modificó ningún dato en la base real: toda la verificación corrió sobre el build y los tests existentes del repositorio.

## Fuera de alcance de esta verificación (quedó pendiente en las propias issues/PR)

- **PR #550:** revisar si queda algún otro sitio con `GetUtcNow().Date`/`UtcDateTime` comparado contra una vigencia, fuera de los ya listados en el issue — no se hizo una búsqueda exhaustiva adicional a la que ya documentó el propio PR.
- **PR #551:** confirmar en QA desplegado, con datos reales de un cliente con diccionario, que la vista previa y el guardado quedan sincronizados (no solo validado con los tests existentes).
- **PR #552:** el front debe empezar a enviar `fuente` al editar — avisar cuando esto esté desplegado en QA (nota explícita del propio issue #549).

## Nota sobre la PR #548 y #554

La PR **#554** no se tocó en esta ronda: su rama parte literalmente de la de **#548** (incluye sus commits), y #548 la va a rebasar/ajustar directamente dguerraBSSL. Se deja para una ronda posterior, una vez #548 esté fusionado.
