# PR #544 — fix: el tiempo de costeo del Tablero cuenta las solicitudes creadas por captura

- **Issue:** [#543](https://github.com/InnovacionIA-proyectos/NEXO/issues/543) (S9-HU-21.2)
- **PR:** [#544](https://github.com/InnovacionIA-proyectos/NEXO/pull/544)
- **Fecha de verificación:** 2026-12-11

## Qué arregla

En el Tablero, «Tiempo de costeo del pliego» y «Pliegos bajo 10 minutos» solo contaban las
solicitudes creadas por `lineas:bulk` (las que tienen saga `clsEstadoAutoCosteo`). Las creadas por
`POST /api/captura-solicitudes` (Comercial y Cotifly) nunca generan esa saga, así que no entraban
y los dos indicadores salían «Sin datos» aunque hubiera solicitudes costeadas y entregadas.

`clsMetricasAdapter.KpisPilotoAsync` ahora suma también las solicitudes sin saga
(`TiemposPorCapturaAsync`):
- 100 % automática (`Estado` Autocosteada o Entregada, con `AutocosteadaAt`): `AutocosteadaAt - CreatedAt`.
- Con intervención manual: primera `Cotizacion.EntregadaAt - CreatedAt`; sin entregar no entra.
- Una solicitud con saga (recibió líneas luego por `lineas:bulk`) se mide solo por la saga, nunca
  dos veces (`TiemposPorCapturaAsync` excluye explícitamente las que tienen fila en
  `clsEstadoAutoCosteo`).
- `desde`/`hasta` filtran por `CreatedAt` de la solicitud; `tamano` usa su número de líneas.
- Sin cambios de esquema ni de contrato (`clsKpisPilotoDto` no cambia de campos).

## Verificación realizada

### Código
- Revisado `clsMetricasAdapter.KpisPilotoAsync`/`TiemposPorCapturaAsync`: la exclusión mutua con
  la saga es explícita (`!db.Set<clsEstadoAutoCosteo>().Any(...)`), y el caso "Autocosteada que
  luego se entregó" sigue usando `AutocosteadaAt` (no se cuenta por `EntregadaAt`), consistente
  con la tabla de definiciones de la issue.
- `CumplimientoAsync` y el resto de `KpisPilotoAsync` no cambian.

### Build y pruebas
- `git merge-tree` (QA + PR #544 + PR #547): limpio, sin conflictos.
- Build Release: correcto, 0 errores.
- `Nexo.Domain.Tests`: 255/255 (sin cambios, la PR no toca Domain).
- `Nexo.Application.Tests`: 1799/1799 (sin cambios, la PR no toca Application).
- `Nexo.Api.Tests` contra la base real del CI (combinado con la #547, ver más abajo): **1397/1397**,
  0 fallos, 24 omitidas (igual que siempre). Se confirmaron en verde, entre otras:
  `clsMetricasTableroTests.Las_solicitudes_por_captura_miden_el_costeo_automatico_o_la_entrega_y_ninguna_se_cuenta_dos_veces`,
  `clsMetricasTableroTests.El_pliego_con_intervencion_manual_mide_hasta_la_entrega_no_hasta_que_el_robot_termino`,
  `clsMetricasTableroTests.El_tamano_de_una_solicitud_por_captura_sale_de_su_numero_de_lineas` (los
  3 tamaños), `clsMetricasTableroTests.El_rango_de_fechas_de_las_solicitudes_por_captura_usa_su_fecha_de_creacion`.
- Las pruebas siembran sus propias filas en un rango de fechas futuro aislado (años 2031-2032) y
  las borran en un `finally`, sin dejar datos de prueba en la base compartida.

## Pendiente (de la propia issue #543)
- Verificar en QA, después del despliegue, que al crear y costear una solicitud nueva por captura
  los dos indicadores dejan de decir «Sin datos».
- Decisión con Sara sobre si aproximar `AutocosteadaAt` para solicitudes viejas que ya quedaron
  Autocosteadas antes de que existiera ese campo (por ahora quedan fuera del indicador).

## Resultado
PR #544 fusionada a `QA`.
