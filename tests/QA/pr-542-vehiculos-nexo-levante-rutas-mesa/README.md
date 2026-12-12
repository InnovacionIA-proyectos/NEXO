# PR #542 — S9-HU-04.6: vehículos de NEXO en reglas, municipio del levante y la devolución, rutas homónimas y Mesa más rápida

- **Issue:** [#541](https://github.com/InnovacionIA-proyectos/NEXO/issues/541)
- **PR:** [#542](https://github.com/InnovacionIA-proyectos/NEXO/pull/542)
- **Merge commit en QA:** `f5e67ca9ee88cd0a0ab8d63c45fe4052a4d9c60d`
- **Fecha de verificación:** 2026-12-11

## Alcance (5 sub-temas de la issue #541)

1. **Reglas Solo SICE-TAC con códigos de vehículo de NEXO:** el lote y el Excel ahora validan contra
   `IVehiculosNexoPort.ListarCodigosAsync` (`GET /api/catalogos/vehiculos-nexo`) en vez del catálogo SAP
   (`ITiposVehiculoPort`). Crear una regla de a una y tarifas plaza no cambian.
2. **Municipio del levante y la devolución del contenedor:** nuevos campos opcionales
   `ciudadLevanteMunicipioId` / `ciudadDevolucionMunicipioId` en `POST /api/solicitudes`,
   `lineas:bulk` y `POST /api/captura-solicitudes`; se guarda el nombre oficial y el id; un id
   inexistente da 400 `MUNICIPIO_NO_ENCONTRADO` y no guarda nada; `GET /api/solicitudes/{id}`
   devuelve los dos ids; el costeo del tramo vacío usa el DANE del municipio guardado (sin id,
   sigue por nombre). Columnas nuevas `CiudadLevanteMunicipioId`/`CiudadDevolucionMunicipioId` en
   `tbl_lineas_solicitud` (FK a `tbl_municipios` + índice cada una).
3. **Rutas homónimas:** la búsqueda por ids de municipio recorre todas las rutas; por texto solo
   sirve una ruta sin otro municipio en los extremos; si el texto ya es de una ruta con otro
   municipio se crea una nueva con el departamento (y el DANE si hace falta) en el extremo que
   choca. Al indexar rutas con el mismo texto normalizado gana la de más municipios y, entre
   iguales, la más antigua.
4. **Mesa más rápida:** `GET /api/solicitudes/{id}` (= `clsObtenerCosteoQuery`) ahora consulta el
   piso SICE-TAC una sola vez por combinación ruta+vehículo+tipología (en paralelo acotado con
   `SemaphoreSlim`) y trae las históricas de todas las líneas agrupadas por tipología, en vez de
   una consulta por línea. La forma de la respuesta no cambia.
5. **`aplicar-mapeo`:** una fila sin peso ya no es error (pasa con el peso vacío); se devuelven
   todas las filas con error (antes se cortaba en 100) con sus primeros 5 motivos; un peso con
   unidad o en rango se lee en kg ("4.5 ton" = 4.500, "de 8 a 17 ton" = 17.000 con el tope del
   rango).

## Verificación realizada

### Código
- Revisado `clsCatalogoDeReglas.CodigosVehiculoAsync` y sus dos llamadores
  (`clsCrearReglasSoloSicetacEnLoteCommand`, `clsImportarReglasSoloSicetacExcelCommand`): cambian
  de `ITiposVehiculoPort` a `IVehiculosNexoPort` exactamente como pide la issue; el mensaje de
  rechazo no cambia.
- Revisado `clsCiudadesDeContenedor.Resolver`/`ResolverLineasAsync`: valida el id de municipio
  contra el catálogo cargado (lanza `MUNICIPIO_NO_ENCONTRADO` si no existe) y compara el levante
  contra el origen por id cuando los dos lo traen, por nombre si no.
- Revisado `clsPropuestaTarifaAdapter.ResolverDaneCiudadAsync`: con `municipioId` presente usa el
  DANE exacto de `tbl_municipios`; sin id cae a la búsqueda por nombre (como antes).
- Revisado `clsResolucionDeCatalogos.ResolverRuta`: primero busca por municipios en todas las
  rutas (gana la que coincide por texto y, si ninguna, la más antigua), luego por texto (solo si
  es compatible con los municipios ya guardados), y si el texto es de una ruta con otro municipio
  crea una nueva con el extremo en conflicto renombrado (`NombreConDepartamento`).
- Revisado `clsObtenerCosteoQuery.PisosVigentesAsync`/`clsEfTarifasCosteoRepository`: deduplica
  las claves de piso y agrupa las históricas por tipología+lote de rutas, confirmando el mecanismo
  descrito en la issue para la Mesa.
- Revisado `clsConversoresDeCelda.TryPeso`: regex de peso simple y en rango con unidad
  (`KilosPorUnidad`), toma el tope del rango.
- `GET /api/solicitudes/{id}` resuelto como el mismo `clsObtenerCosteoQueryHandler` —
  `clsLineaCosteoDto` ya expone `CiudadLevanteMunicipioId`/`CiudadDevolucionMunicipioId`.

### Compilación y pruebas unitarias
- `git merge-tree --write-tree origin/QA pr542` → fast-forward limpio (pr542 es descendiente
  directo de QA), sin conflictos.
- Build Release completo: correcto, 0 errores.
- `Nexo.Domain.Tests`: **255/255** (sin cambios respecto al baseline).
- `Nexo.Application.Tests`: **1799/1799** (+52 sobre el baseline anterior de 1747; coincide con lo
  que reportó el autor en su copia local).

### Migración de la base del CI
Las columnas `CiudadLevanteMunicipioId`/`CiudadDevolucionMunicipioId` no existían aún en
`dbInformesAutomatizados_Pruebas.db_NEXO` (sí existían, vacías, en `dbTarifario_Nexo_Pruebas.dbo`,
la base de la app). Con autorización explícita del usuario, se aplicó el script de la propia PR
(`database/scripts/S9-HU-04.6_municipio_ciudades_contenedor.sql`, con el esquema sustituido de
`[dbo]` a `[db_NEXO]`) contra la base del CI. El script es idempotente (`COL_LENGTH(...) IS NULL`
antes de cada `ALTER TABLE ADD`, `IF NOT EXISTS` antes de cada FK/índice): solo agregó las 2
columnas, 2 FKs y 2 índices — **0 filas de datos tocadas**. Confirmado antes y después con
`COL_LENGTH`.

### Pruebas de API contra la base real del CI
`Nexo.Api.Tests` contra `dbInformesAutomatizados_Pruebas` (tras la migración anterior):

```
Correctas! - Con error: 0, Superado: 1376, Omitido: 24, Total: 1400, Duración: 6 m 7 s
```

0 fallos, 0 flakes. Incluye, entre otras, todas las pruebas nuevas de los 5 sub-temas:
- `clsCiudadesDeContenedorApiTests` (9 pruebas: creación con id, id inexistente → 400, levante
  igual al origen, `lineas:bulk`, captura, `GET` devuelve los ids, línea sin ids se guarda como
  siempre).
- `clsResolverCatalogosMunicipioApiTests` (rutas homónimas: municipios distintos → rutas
  distintas con el departamento en el nombre, ruta existente sin municipios los recibe, ids
  encuentran la ruta aunque el texto sea otro).
- `clsMesaHistoricasPorLoteTests.Cada_linea_recibe_las_5_mas_recientes_de_su_ruta_y_tipologia_y_las_de_otras_rutas_no_se_mezclan`.
- `clsReglasSoloSicetacLoteTests` y `clsCatalogosYExportReglasTests` ajustadas al catálogo de
  NEXO.
- `clsSicetacPeriodoYTramosVaciosTests.El_retorno_usa_el_DANE_del_municipio_guardado_y_no_el_nombre_de_la_ciudad`
  — la prueba que el autor no pudo correr localmente (necesita DWSice) **pasó** aquí contra el CI.

## Pendiente (fuera del alcance de esta verificación)
- Medir en el ambiente de QA real el tiempo de apertura de una licitación de ~2.000 líneas en la
  Mesa (objetivo < 30 s). No se midió aquí: el worktree de verificación no tiene acceso al
  ambiente de QA (solo a la base del CI), y crear una licitación de ese tamaño en una base
  compartida para medir tiempos no es parte de esta verificación. La lógica de deduplicación de
  consultas (`clsObtenerCosteoQuery.PisosVigentesAsync`) está probada unitariamente
  (`clsObtenerCosteoLicitacionGrandeTests`) y confirma que cada combinación se consulta una sola
  vez, consistente con el enfoque propuesto para bajar el tiempo.

## Resultado
PR #542 fusionada a `QA` (commit `f5e67ca9ee88cd0a0ab8d63c45fe4052a4d9c60d`).
