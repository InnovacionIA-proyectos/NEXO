# PR #547 — fix: buscar clientes desde el Diccionario con los roles que escriben en él

- **Issue:** [#546](https://github.com/InnovacionIA-proyectos/NEXO/issues/546) (S9-HU-34.19)
- **PR:** [#547](https://github.com/InnovacionIA-proyectos/NEXO/pull/547)
- **Fecha de verificación:** 2026-12-11

## Qué arregla

`GET /api/captura-solicitudes/clientes` (la búsqueda que usa el campo de cliente del Diccionario)
solo aceptaba Comercial y Admin, pero el Diccionario del cliente lo pueden escribir también
AdminBiblioteca y AdminTarifas — esos dos roles no podían buscar por nombre al crear un término
«Un cliente» y solo podían escribir el NIT de memoria.

Cambio (camino 1 de la issue, el recomendado): se amplían los roles de ese endpoint a los mismos
cuatro que ya podían escribir en el Diccionario (`Comercial,AdminBiblioteca,AdminTarifas,Admin`),
en una sola constante nueva (`clsRolesDeCliente.DiccionarioYBusqueda`) que ahora comparten el
`clsDiccionarioClienteController` (escritura) y el `clsCapturaSolicitudesController` (búsqueda),
para que no se vuelvan a separar. La respuesta no cambia. El resto de
`/api/captura-solicitudes` (crear, analizar-excel, sugerir-mapeo, aplicar-mapeo,
normalizar-valores, desglosar-valores, desgloses-cliente, aprovisionamiento) sigue en Comercial y
Admin.

## Verificación realizada

### Código
- Revisado `clsRolesDeCliente.DiccionarioYBusqueda`: una sola constante con los 4 roles.
- Revisado `clsDiccionarioClienteController.RolesEscritura` y
  `clsCapturaSolicitudesController.Clientes` (`[Authorize(Roles = ...)]`): ambos apuntan a la
  misma constante; el resto de los endpoints del controlador de captura no se tocó.
- Según la issue, deliberadamente **no** se agregó `PoliticaListadosEstandar` (límite de
  solicitudes): cortaría al Comercial y a Cotifly mientras escriben, porque esa política cuenta
  por rol y no por persona. Confirmado que el código no la agrega.

### Build y pruebas
- `git merge-tree` (QA + PR #544 + PR #547): limpio, sin conflictos.
- Build Release: correcto, 0 errores.
- `Nexo.Domain.Tests`: 255/255 (sin cambios).
- `Nexo.Application.Tests`: 1799/1799 (sin cambios; la PR solo toca Nexo.Api).
- `Nexo.Api.Tests` contra la base real del CI (combinado con la #544): **1397/1397**, 0 fallos,
  24 omitidas. Se confirmaron en verde, entre otras, todas las de
  `clsBuscarClientesRolesApiTests`: los 4 roles que ahora entran (Comercial, AdminBiblioteca,
  AdminTarifas, Admin), los 2 que siguen en 403 (LiderProceso, ServiciosLogisticos), búsqueda por
  nombre/NIT/BP con AdminTarifas, prospectos con AdminBiblioteca, y que el resto de la captura
  sigue restringida a Comercial/Admin para los otros 4 roles.

## Pendiente (de la propia issue #546)
- Verificar en QA, después del despliegue, con AdminTarifas y AdminBiblioteca: «Diccionario del
  cliente» → «Nuevo término» → «Un cliente», escribir parte del nombre y poder elegir un cliente.
  Confirmar que Comercial y Admin siguen igual.

## Resultado
PR #547 fusionada a `QA`.
