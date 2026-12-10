# Verificación QA — PR #539: desglosar con IA las columnas mezcladas y guardar el desglose por cliente

Cierra #535 (S9-HU-34.17). La más grande de las 3 de esta ronda (23 archivos). Parte B trae cambio de
esquema real (único entre las 3).

## Qué cambia

**Parte A — `POST /api/captura-solicitudes/desglosar-valores`:**
- La IA reparte cada texto compuesto («Turbo Hasta 4.5 ton») en los campos de NEXO (vehículo, peso, clase de
  viaje, carrocería, etc.) usando listas cerradas que manda el front. No guarda nada.
- Lotes de 25 textos, hasta 4 llamadas en paralelo, apodos de `tbl_alias_elementos` (máx. 12 por código, los
  más cortos primero). Nueva función `clsFuncionIa.ImportacionExcel` ya existente se reutiliza; registro de
  uso en `tbl_ia_uso` serializado con un `SemaphoreSlim` nuevo en `clsAsistenteIaConRegistro` (necesario
  porque ahora varias llamadas comparten el mismo `DbContext` del request en paralelo — antes solo había una
  llamada a la vez por request).
- Manejo de fallos: IA apagada, tope diario alcanzado, respuesta del proveedor fallida o ilegible, todo con
  avisos específicos; si **todos** los lotes fallan, los textos quedan sin desglose con el código de motivo.

**Parte B — guardar desglose por cliente:**
- 2 tablas nuevas: `tbl_desgloses_cliente` (un texto confirmado por fila, `Valores` es JSON validado con
  `CHECK (ISJSON(...) = 1)`) y `tbl_instrucciones_desglose_cliente` (una explicación por cliente y campo).
  Esquema sin migración de EF (igual que `tbl_diccionario_cliente`): vive en `ESQUEMA_NEXO.sql` + script
  idempotente aparte.
- `GET`/`PUT /api/captura-solicitudes/desgloses-cliente`: upsert por texto normalizado; `PUT` es **todo o
  nada** (a diferencia de `PUT /diccionario-cliente/valores` de la #538): se valida todo el cuerpo antes de
  tocar el cliente, se guarda en un solo `SaveChangesAsync`, con reintento ante choque de índice único.
- `desglosar-valores` con `clienteId`/`clienteNit` + `campo`: los textos ya guardados salen con
  `origen: guardado` **sin llamar a la IA**; si todos ya están guardados, ni siquiera se llama (nueva
  constante `clsMotivosSinIa.NoUsada = "IA_NO_USADA"`, agregada en esta PR a `IAsistenteIaPort.cs` — la issue
  advertía que solo existía en la rama `DEPLOY`, **confirmado que esta PR sí la agrega en `QA`**, no falta).

## Acción de datos aplicada antes de testear

El script `database/scripts/S9-HU-34.17_desgloses_cliente.sql` ya estaba aplicado (según la propia PR) en
`dbTarifario_Nexo_Pruebas.dbo` (la base de la app), pero **no** en `dbInformesAutomatizados_Pruebas.db_NEXO`
(la del CI) — confirmado con `OBJECT_ID` antes de empezar (ambas tablas devolvían `NULL`). Con autorización,
se corrió el script completo contra `db_NEXO` (reemplazando `[dbo]` por `[db_NEXO]`, como indica su propio
encabezado). Verificado después: ambas tablas y sus 2 índices únicos (`IX_desgloses_cliente_Texto`,
`IX_instrucciones_desglose_cliente_Campo`) existen. El script no toca datos existentes (solo crea tablas) y
es idempotente.

## Verificación hecha

1. **Issue #535 leída completa**: 20 criterios de aceptación explícitos con ejemplos concretos texto→desglose.
   La issue especifica con exactitud el formato del mensaje a la IA (bloques COLUMNA/EXPLICACIÓN/LISTAS/
   TEXTOS), instrucciones de sistema literales y el esquema JSON — confirmado que `clsPromptDesglose.cs` las
   reproduce tal cual, no una paráfrasis.
2. **Código real leído completo**: `clsDesglosarValoresQueryHandler.Handle` (separación guardados/nuevos
   antes de decidir si llamar IA; `EnOrden()` preserva el orden de entrada; casos "todos fallan" vs. "algunos
   fallan" con sus avisos exactos); `clsGuardarDesglosesClienteCommandHandler.Guardar` (validación completa
   antes de tocar cliente, todo-o-nada real, reintento ante choque único); `clsEfDesglosesClienteRepository`
   (mismo patrón que el repositorio de diccionario de la #538); el `SemaphoreSlim` nuevo en
   `clsAsistenteIaConRegistro` (justificado: antes de esta PR nunca había llamadas paralelas al mismo
   `DbContext` de registro de uso dentro del mismo request).
3. **Esquema verificado exacto**: `ESQUEMA_NEXO.sql` y el mapeo en `clsNexoDbContext` coinciden campo por
   campo y constraint por constraint con el script `S9-HU-34.17_desgloses_cliente.sql`.
4. **Tests nuevos leídos completos** (`clsDesglosarValoresTests` 647 líneas, `clsDesglosesClienteTests` 483
   líneas, `clsDesgloseValoresApiTests` 232 líneas nuevo): cubren lotes paralelos, textos guardados sin IA,
   "todos guardados" sin llamar IA, tope diario, respuesta ilegible/truncada, todo-o-nada al guardar,
   choque único con reintento.
5. **Riesgo de conflicto descartado**: el diff de dos puntas contra `QA` mostraba también los cambios de la
   PR #533 (ya mergeada) — espejismo porque esta rama es anterior. `git merge-tree` limpio contra `QA` y
   contra `QA` + PR #537 + PR #538 juntas (verificadas en conjunto).
6. **Compilación y pruebas corridas sobre el estado real tras el merge de las 3 PRs juntas** (ya con las
   tablas creadas en `db_NEXO`):
   - `Nexo.Domain.Tests`: **255/255**.
   - `Nexo.Application.Tests`: **1747/1747** (158 nuevas entre las 3 PRs).
   - `Nexo.Api.Tests` completa: **1364 superadas**, 24 omitidas, **0 fallidas** (limpia en la primera
     corrida, sin flakes, incluidos los tests de API que ya ejercitan las tablas nuevas contra la base real).

## Resultado

Implementación completa y fiel a los 20 criterios de aceptación de la issue #535, con su cambio de esquema
aplicado y verificado en la base real del CI antes de correr la suite.

**Veredicto: apto para mergear a QA.**
