# Verificación QA — PR #522: nombre del comercial y búsqueda en la Bandeja

Cierra #476 (S9-HU-20.9) y #494 (S9-HU-23.8, título real "Bandeja: búsqueda por cliente y comercial en el API").

## Qué cambia

**Nombre del comercial (#476):**
- `clsNombreComercial.Resolver`: el nombre enviado (limpio, máx. 200, 400 si se excede) o, si no vino (vacío/
  solo espacios), el del usuario autenticado (truncado a 200 si hiciera falta, sin rechazarlo).
- `POST /api/captura-solicitudes` recibe `nombreComercial` en el nivel raíz; `clsCrearSolicitudCommand` y el
  seeder de demo también lo guardan.
- `nombreComercial` sale en el costeo y en cada fila de la Bandeja.

**Búsqueda en la Bandeja (#494):**
- `clsEfSolicitudesCatalogoRepository.FiltrarPorTexto`: "contiene" sin mayúsculas/tildes (collation
  `Latin1_General_CI_AI`) en cliente, comercial o NIT (el NIT solo compara dígitos, y solo cuando el texto
  "parece un NIT" — dígitos/puntos/guiones/espacios). Escapa los comodines `%`/`_`/`[` de SQL para que se
  busquen como texto literal, no como patrón.
- El filtro va en la consulta (antes de paginar), así que `total` corresponde a lo encontrado.

## Verificación hecha

1. **Issues #476 y #494 leídas completas** (vía subagente): confirman exactamente los 5 + 4 criterios de
   aceptación que implementa el código (campo en el nivel raíz, 200 caracteres, fallback al usuario, Mesa/
   Bandeja, búsqueda contiene sin tildes, NIT solo dígitos, Comercial aislado a lo suyo).
2. **Código real leído completo**: `clsNombreComercial.cs`, `clsObtenerBandejaQuery.cs`,
   `clsEfSolicitudesCatalogoRepository.FiltrarPorTexto` — el escape de comodines SQL y el guard de "parece un
   NIT" evitan falsos positivos (un nombre con dígitos no debería traer NIT al azar).
3. **Tests nuevos revisados** (`clsNombreComercialYBusquedaApiTests`): auto-contenidos (clase `clsEscenario`
   con su propio `Dispose`), cubren captura con/sin/demasiado nombre, costeo, y Bandeja por cliente/NIT/
   comercial con aislamiento de Comercial y paginación.
4. **Riesgo de conflicto descartado**: el diff de `CONTRATO.md` contra `QA` parecía borrar el párrafo "Cómo
   se busca la ciudad" (PR #517, ya mergeada), porque esta rama es anterior a esa PR. Verificado con
   `git merge-tree` que el merge real a 3 vías conserva ambos textos sin conflicto.
5. **Compilación real** (worktree aparte, Release): sin errores.
6. **Tests reales corridos contra la base real de QA**:
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: **1479/1479** (coincide con la PR).
   - `Nexo.Api.Tests` completa: **1267 superadas** (20 más que la base, coincide exactamente con lo que
     reporta la PR), 24 omitidas (igual que la verificación anterior), **0 fallidas**.

## Resultado

Implementación completa y fiel a los criterios de aceptación de ambas issues, con tests exhaustivos y
auto-limpiables, documentación consistente.

**Veredicto: apto para mergear a QA.**
