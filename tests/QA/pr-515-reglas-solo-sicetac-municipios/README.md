# Verificación QA — PR #515: Reglas Solo SICE-TAC — exportar con nombres y crear solo con municipios válidos

Cierra #500 (S9-HU-04.3).

## Qué cambia

- **Exportar** (`clsExportadorReglasSoloSicetacExcelAdapter`): los 7 encabezados exactos que pide la issue
  (Origen, Departamento origen, Código DANE origen, Destino, Departamento destino, Código DANE destino, Tipo
  de vehículo), códigos como texto para no perder el cero inicial. La plantilla trae las mismas columnas con
  una fila de ejemplo.
- **`POST /api/reglas-solo-sicetac/lote`** (nuevo, `clsCrearReglasSoloSicetacEnLoteCommand`): crea reglas ya
  verificadas por el front, parcial (`{ creadas, omitidas: [{ fila, motivo }] }`), máximo 1.000 por lote.
- **`clsEvaluadorDeReglas`** (nuevo, compartido entre el lote y `importar-excel`): valida duplicado ANTES que
  el catálogo (una regla ya guardada nunca es "inválida", aunque su vehículo no esté en el catálogo de SAP,
  como `3S2`/`2L3`), rechaza origen/destino que no sea código DANE de `tbl_municipios`, completa a 8 dígitos
  un código sin el cero inicial.
- **`importar-excel`**: se conserva por compatibilidad, ahora rechaza origen/destino que no sean código DANE
  con el mensaje exacto de la issue; el lector (`clsExcelReglasSoloSicetacAdapter`) prioriza la columna
  "Código DANE origen/destino" si existe, y cae a "Origen"/"Destino" en archivos antiguos de 3 columnas.
- `CONTRATO.md` documenta el endpoint nuevo y el contrato actualizado de exportar/importar/plantilla.

## Verificación hecha

1. **Código real leído completo**: `clsEvaluadorDeReglas`, `clsCrearReglasSoloSicetacEnLoteCommand`,
   `clsImportarReglasSoloSicetacExcelCommand`, el exportador y el lector de Excel — los 3 criterios de
   aceptación de la issue #500 se cumplen exactamente (encabezados, rechazo de texto no-DANE con el mensaje
   literal, lote parcial con motivo por fila).
2. **Riesgo de conflicto de documentación descartado**: el diff de `CONTRATO.md` contra `QA` parecía *borrar*
   las líneas de `RETORNO_BAJO_PISO_SICETAC` (PR #513), porque esta rama se creó antes de esa PR. Verificado
   con `git merge-tree` que el merge real a 3 vías no pierde nada: el árbol resultante tiene las líneas de
   ambas PRs (`RETORNO_BAJO_PISO_SICETAC`, `retornaContenedor` y `POST .../lote`) — confirmado leyendo el
   `CONTRATO.md` del árbol fusionado.
3. **Compilación real** (worktree aparte, Release): sin errores.
4. **Tests reales corridos contra la base real de QA**:
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: **1425/1425** (coincide con lo que reporta la PR).
   - `Nexo.Api.Tests` completa: **1237 superadas** (16 más que la base, por los tests nuevos del lote, la
     exportación, la importación y los roles), 22 omitidas (igual que siempre), **0 fallidas** — las fallas
     de entorno local que menciona la PR no aparecen contra la base real de QA.

## Resultado

Diseño sólido (evaluador compartido, orden correcto duplicado-antes-que-catálogo), cumple los criterios de
aceptación, sin conflicto real con la PR #513 ya mergeada.

**Veredicto: apto para mergear a QA.**
