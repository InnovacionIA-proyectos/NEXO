# Verificación QA — PR #460: separar una columna en varias desde la receta de lectura

Cierra #458.

## Qué cambia

Nueva operación opcional `separar` en `clsRecetaHoja` (receta de lectura de Excel): parte una celda en N
columnas por un separador, en código (sin IA en la ejecución). La IA (`clsPromptReceta`) solo la propone cuando
la persona lo pide en el chat o la columna evidentemente trae dos datos.

## Verificación hecha

1. **`clsSeparadorDeTexto.cs`** (código real leído): cubre todos los separadores que pide la issue #457 —
   guion y variantes (`-`, `–`, `—`), `/`, `\`, `|`, `,`, `;`, `+`, flechas (`→`, `->`, `=>`, `>`), `x`/`X`/`×`
   entre números, palabras (`a`, `hacia`, `hasta`, `y`, sin mayúsculas ni tildes), salto de línea y paréntesis
   (`BOGOTÁ (CUNDINAMARCA)`). Prefiere el separador con espacios cuando existe. `aparicion` (`primera`/`ultima`)
   evita partir por todas las apariciones de una palabra como «y». Nunca inventa valores: solo parte si da
   exactamente el número de partes pedido.
2. **`clsEjecutorDeReceta.AplicarSeparaciones`**: una celda que no da las partes esperadas queda entera en la
   primera columna (resto vacío) y se avisa con el número de fila, sin inventar valores — exactamente el criterio
   de la issue. Funciona sobre tablas simples y cruzadas (etiquetas); un nombre repetido con otra columna se
   distingue con un número y se avisa.
3. **`clsValidadorDeReceta.ValidarSeparaciones`**: valida columna existente y que se lea en la hoja, separador
   no vacío/entendible, 2 a 10 nombres sin repetir ni chocar con otras columnas de la hoja, aparición válida,
   máximo 20 separaciones por hoja, paréntesis solo con 2 partes.
4. **Tests reales corridos** (worktree aparte, contra la base real de QA `dbInformesAutomatizados_Pruebas`,
   esquema `db_NEXO`):
   - `Nexo.Domain.Tests`: 205/205.
   - `Nexo.Application.Tests`: **1419/1419** (incluye 59 del separador y 36 del ejecutor/validador/serialización,
     con los casos exactos de la issue: `MEDELLIN - BOGOTA`, `2S2 / 40HC`, `MEDELLIN - RIONEGRO - BOGOTA` en 3
     partes, separadores de palabra `a`/`hacia`/`hasta`/`y`, salto de línea, paréntesis).
   - `Nexo.Api.Tests` filtrado a `clsRecetasLecturaApiTests`: **9/9** (ninguna llama a la IA real).
5. **`CONTRATO.md`** y **`docs/integraciones/NEXO-CONTRATO-INTEGRACION-COTIFLY.md`**: documentan `separar` con
   el mismo comportamiento que el código (separadores soportados, `aparicion`, avisos, errores `RECETA_INVALIDA`).
   `dividir_origen_destino` de `aplicar-mapeo` queda sin cambios, como indica la PR.
6. **Compatibilidad hacia atrás**: `separar` es opcional; una receta sin él se lee igual que antes (sin cambios
   de base de datos ni de contrato para el front).

## Resultado

Cumple los criterios de aceptación obligatorios de la issue #458 (operación en la receta, ejecución en código,
validación, prompt de la IA, los dos ejemplos de la issue, receta reaplicable sin IA, receta sin la operación
no cambia). No se corrieron las 3 llamadas a la IA real documentadas en la PR (quedan como evidencia del autor).

**Veredicto: apto para mergear a QA.**
