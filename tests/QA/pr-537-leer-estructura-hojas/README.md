# Verificación QA — PR #537: respuesta más corta de la IA y elegir hojas en leer-estructura

Cierra #534 (S9-HU-34.16). Depende de nada. Sale directo de la prueba real de licitación de cliente (#482).

## Qué cambia

1. **Respuesta más corta de la IA** (`clsPromptReceta.cs`): `resumen` pasa de "dos o tres frases" a **una sola
   frase de máximo 25 palabras**, en lenguaje de negocio, sin letras de columna/filas ni hojas descartadas;
   `dudas` pasa de hasta 5 a **máximo 3** (constante `MaxDudas`), cada una de una línea, sin razonar ni citar
   columnas/filas. Al leer la respuesta de la IA, se recortan a las primeras 3 aunque mande más.
2. **Elegir hojas en `leer-estructura`** (`clsHojasElegidas`, nuevo): campo `hojas` opcional (multipart, un
   campo por hoja). Nombres normalizados (sin mayúsculas/tildes/espacios de más); vacíos y repetidos se
   ignoran; una hoja que no existe → `400 HOJA_NO_EXISTE` **antes** de llamar a la IA. Con `hojas`: la IA y la
   lectura simple reciben solo esas; un formato guardado se usa sin IA solo si lee **todas** las elegidas (si
   no, sigue el camino de "formato cambió"); la receta resultante deja `usar: false` en las no elegidas
   (`Restringir`, que respeta el comodín `*` si ya cubría esa hoja). Con `receta` sin `instrucciones` (se
   ejecuta tal cual), `hojas` se ignora por completo, sin validar siquiera que exista.

## Verificación hecha

1. **Issue #534 leída completa**: 11 criterios de aceptación explícitos (mayúsculas/espacios en nombres de
   hoja, formato guardado parcial vs. completo, `receta` sola con hoja inexistente no da error, etc.), todos
   cubiertos por `clsHojasElegidas.Resolver`/`LeeTodas`/`Restringir` y por el cambio de criterios 6/7 del
   prompt.
2. **Código real leído completo**: `clsLeerEstructuraCommandHandler.Handle` — el único punto donde `elegidas`
   se calcula (saltándose la validación cuando `enviada is not null && instrucciones is null`, como pide la
   issue), se usa para decidir si el formato guardado aplica sin IA (`LeeTodas`), se pasa a la IA/lectura
   simple (`hojasParaIa`), y al final restringe la receta devuelta (`Restringir`) — exactamente el orden que
   describe la issue.
3. **Tests nuevos leídos completos** (`clsLecturaEstructuraTests`, 250 líneas): cubren hoja inexistente (400
   antes de IA), nombres con mayúsculas/tildes/espacios, formato guardado completo vs. parcial, receta sola
   con hoja inexistente (sin error), comodín `*` preservado al restringir.
4. **Riesgo de conflicto descartado**: el diff de dos puntas contra `QA` actual mostraba también los cambios
   de la PR #533 (Extradimensionado, ya mergeada) — espejismo porque esta rama es anterior a esa. Confirmado
   con `git merge-tree`: merge limpio contra `QA` y contra `QA` + PR #538 + PR #539 juntas (las 3 únicas PRs
   abiertas en este momento, verificadas en conjunto).
5. **Compilación y pruebas corridas sobre el estado real tras el merge de las 3 PRs juntas** (`git merge-tree`
   + `git commit-tree` encadenados: `QA` + #537 + #538 + #539):
   - `Nexo.Domain.Tests`: **255/255**.
   - `Nexo.Application.Tests`: **1747/1747**.
   - `Nexo.Api.Tests` completa: **1364 superadas**, 24 omitidas, **0 fallidas** (limpia en la primera
     corrida, sin flakes).

## Resultado

Implementación completa y fiel a los 11 criterios de aceptación de la issue #534, sin cambios de datos.

**Veredicto: apto para mergear a QA.**
