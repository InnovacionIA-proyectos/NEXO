# Verificación QA — PR #530: la Mesa recibe la ciudad de devolución y la de levante del contenedor

Cierra #529 (S9-HU-20.11).

## Qué cambia

- `clsLineaCosteoDto` (`clsObtenerCosteoQuery`) gana 3 campos opcionales al final (sin romper nada existente):
  `CiudadDevolucionContenedor`, `LevanteContenedorDiferente`, `CiudadLevanteContenedor`.
- Se llenan directamente desde la línea (`tbl_lineas_solicitud`), que ya los guarda desde antes (S9-HU-14.3/
  captura). No hay cambio de base ni de lógica de costeo/propuesta: solo se expone lo que ya existía.

## Verificación hecha

1. **Issue #529 leída completa**: el problema era que `clsObtenerCosteoQuery.cs:57-70` solo exponía
   `RetornaContenedor` y no las dos ciudades ni el flag de levante diferente, por lo que el front de
   S9-HU-20.7 no podía mostrar "Retorno de contenedor: Sí, a {ciudad}" ni las tarjetas de viaje vacío.
   Los 4 criterios de aceptación son exactamente los que cubre el test nuevo.
2. **Código real leído completo**: los 3 campos ya existen en `clsLineaSolicitud` desde antes (se llenan en
   `clsCapturarSolicitudCommand`); esta PR solo los copia al DTO de costeo. Cero riesgo de romper captura,
   costeo o propuesta porque no se toca ninguno de esos archivos.
3. **Test nuevo revisado** (`clsObtenerCosteoAvisoSicetacTests.La_linea_trae_la_ciudad_de_devolucion_y_la_de_levante_del_contenedor`):
   cubre una línea con retorno+levante diferente y otra sin ninguno de los dos, verificando los 4 campos en
   ambos casos — coincide exactamente con los 4 criterios de aceptación de la issue.
4. **Riesgo de conflicto descartado**: `git merge-tree` contra `QA` actual (y contra `QA` + PR #531 juntas)
   da merge limpio, sin conflictos.
5. **Compilación y pruebas corridas sobre el estado real tras el merge** (`git merge-tree` + `git commit-tree`
   con `QA` + PR #531, verificadas juntas por ser las dos únicas PRs abiertas en este momento):
   - `Nexo.Domain.Tests`: **249/249**.
   - `Nexo.Application.Tests`: **1589/1589** (incluye el test nuevo de esta PR y los 13 nuevos de #531).
   - `Nexo.Api.Tests` completa: **1322 superadas**, 24 omitidas, **1 con error** en la primera corrida
     (`clsPriorizacionSagaTests.Un_cambio_de_parametros_dispara_el_recalculo_sin_esperar_el_tic`, un test de
     sagas/mensajería con temporizador — ninguna de las dos PRs toca ese módulo). Confirmado como flake:
     al correr solo esa clase de pruebas por separado, las 8 (incluida la que había fallado) pasan limpias.

## Resultado

Cambio mínimo y acotado exactamente a los 4 criterios de aceptación de la issue #529, sin tocar base ni
lógica de negocio, sin regresiones.

**Veredicto: apto para mergear a QA.**
