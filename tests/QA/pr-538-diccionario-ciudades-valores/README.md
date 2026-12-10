# Verificación QA — PR #538: ciudades en el diccionario del cliente y guardar varios valores de una vez

Cierra #536 (S9-HU-34.18). Depende de nada (sin tablas nuevas: reutiliza `tbl_diccionario_cliente` y
`tbl_municipios`). Relacionada en dominio con S9-HU-34.17 (#535, PR #539) pero sin dependencia dura.

## Qué cambia

**Parte A — ciudades en el diccionario:**
- Nuevo contexto `ciudad` en `clsTerminoCliente.Contextos`. Un término `valor` con ese contexto guarda el
  **código DANE** (5 u 8 dígitos, sin espacios ni puntos; se normaliza a 8: `05361`→`05361000`); otro formato
  → `400 CODIGO_DANE_INVALIDO`; código que no está en `tbl_municipios` con `Pais='CO'` → `400
  MUNICIPIO_NO_ENCONTRADO`. Se valida contra un catálogo propio (`CodigosDaneDeColombiaAsync`), **no** contra
  `clsCatalogoDeReglas.CodigosDaneAsync` (ese no filtra por país y dejaría pasar Ecuador/Venezuela).
- Aplica a crear y editar; al editar, se re-exige el municipio cada vez que el término sigue siendo `ciudad`
  (aunque el concepto no cambie, p. ej. solo para desactivarlo).
- En `normalizar-valores`, la ciudad del diccionario del cliente **manda sobre todas las reglas** (incluso un
  código DANE escrito en el texto) y resuelve nombres ambiguos, con `origen: diccionario`.

**Parte B — `PUT /api/diccionario-cliente/valores`:**
- Guarda hasta 500 valores de un cliente de una vez. Upsert por (término normalizado + contexto): crea,
  actualiza y reactiva, o cuenta `sinCambios` (concepto igual, comparado exacto). **No es todo o nada**: un
  valor inválido o `null` vuelve en `errores` con su posición y código; los válidos se guardan juntos en un
  solo `SaveChangesAsync`; si ninguno pasa, 200 en ceros sin tocar la base (ni crear el cliente por NIT).
  Repetidos (mismo normalizado+contexto) cuentan una vez, vale el último válido. El catálogo de municipios
  solo se carga si hay alguna ciudad entre los valores. Auditoría `crear_termino`/`editar_termino`. Un choque
  de índice único reintenta todo una vez (nunca 409).

## Verificación hecha

1. **Issue #536 leída completa**: tabla de reglas de validación de `clienteId`/`clienteNit`/`valores` y 10
   criterios de aceptación explícitos, todos cubiertos uno a uno por el código y los tests.
2. **Código real leído completo**: `clsDiccionarioClienteReglas.NormalizarDane`/`CodigosDaneDeColombiaAsync`/
   `MunicipioNoEncontrado`/`ExigirMunicipioSiEsCiudadAsync` (confirmado que filtra `Pais == "CO"`, no
   reutiliza el catálogo genérico que la issue advierte explícitamente no usar); `ReglasDeCiudad` en
   `clsNormalizarValoresQuery` (confirmado que el valor del diccionario se consulta antes que el resto de
   reglas, incluido el regex de código DANE en el texto); `clsGuardarValoresClienteCommandHandler.Guardar`
   (validación por valor, upsert, reintento por choque único, caso "ninguno pasa" sin tocar la base).
3. **Tests nuevos leídos completos** (`clsDiccionarioCiudadesYValoresTests`, 426 líneas; más casos agregados
   en `clsDiccionarioClienteTests` y `clsNormalizarValoresTests`): cubren los formatos válidos/inválidos de
   DANE, municipio fuera de Colombia rechazado, diccionario ganando sobre el regex de texto, guardado parcial
   con `errores` indexados, `sinCambios` con concepto exacto, reintento ante choque único.
4. **Riesgo de conflicto descartado**: el diff de dos puntas contra `QA` mostraba también los cambios de la
   PR #533 (ya mergeada) — espejismo porque esta rama es anterior. `git merge-tree` limpio contra `QA` y
   contra `QA` + PR #537 + PR #539 juntas (verificadas en conjunto, únicas 3 PRs abiertas en este momento).
5. **Compilación y pruebas corridas sobre el estado real tras el merge de las 3 PRs juntas**:
   - `Nexo.Domain.Tests`: **255/255**.
   - `Nexo.Application.Tests`: **1747/1747**.
   - `Nexo.Api.Tests` completa: **1364 superadas**, 24 omitidas, **0 fallidas** (limpia, sin flakes).

## Resultado

Implementación completa y fiel a los 10 criterios de aceptación de la issue #536, sin cambios de esquema.

**Veredicto: apto para mergear a QA.**
