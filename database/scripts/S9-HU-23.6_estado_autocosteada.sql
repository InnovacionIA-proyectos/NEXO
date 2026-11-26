/*
  S9-HU-23.6 · Estado «Autocosteada» en las solicitudes (issue #466)

  Una solicitud es Autocosteada cuando NEXO le puso flete automático a todas sus líneas.
  El backend la mueve sola entre estados (S9-HU-23.3); este script prepara la base y pone al día
  las solicitudes que ya existen.

  Parte A · ANTES de desplegar S9-HU-23.3
    Agrega la columna AutocosteadaAt. Se puede correr varias veces sin error.

  Parte B · DESPUÉS de desplegar S9-HU-23.3
    Pasa a Autocosteada las solicitudes Pendiente o En Costeo con al menos una línea y todas sus
    líneas en AutoResuelta (la misma regla del backend). Si se corre antes, el backend no reconoce
    el valor «Autocosteada» y falla al leer esas solicitudes; por eso la actualización está apagada
    (@EjecutarParteB = 0) y la vista previa sí corre.
    Solo toca las que siguen en Pendiente o En Costeo, así que repetirla no cambia nada.

  Base: dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación).
        Parte A aplicada el 2026-11-26 en dbTarifario_Nexo_Pruebas.dbo y en dbInformesAutomatizados_Pruebas.db_NEXO
        (la base de las pruebas del CI, que debe tener la misma estructura). La Parte B queda pendiente hasta
        desplegar S9-HU-23.3, y solo hace falta en la base en uso.
        Si se aplica en otra base con otro esquema, reemplazar [dbo] por ese esquema.
*/

------------------------------------------------------------------------------------------------
-- Parte A · columna AutocosteadaAt
------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'[dbo].[tbl_solicitudes]', N'AutocosteadaAt') IS NULL
BEGIN
    ALTER TABLE [dbo].[tbl_solicitudes] ADD [AutocosteadaAt] datetimeoffset NULL;
    PRINT N'Parte A: columna AutocosteadaAt agregada.';
END
ELSE
    PRINT N'Parte A: la columna AutocosteadaAt ya existía; no se cambió nada.';
GO

------------------------------------------------------------------------------------------------
-- Parte B · solicitudes que NEXO ya costeó completas
------------------------------------------------------------------------------------------------
DECLARE @EjecutarParteB bit = 0;   -- Cambiar a 1 solo después de desplegar S9-HU-23.3.

-- Candidatas: Pendiente o En Costeo, con al menos una línea y todas sus líneas en AutoResuelta.
-- AutocosteadaAt = fecha del último flete automático de sus líneas (CreatedAt de sus líneas de cotización).
SELECT s.Id,
       s.Estado,
       (SELECT COUNT(*) FROM [dbo].[tbl_lineas_solicitud] l WHERE l.SolicitudId = s.Id) AS Lineas,
       COALESCE(
           (SELECT MAX(cl.CreatedAt)
              FROM [dbo].[tbl_cotizacion_lineas] cl
              JOIN [dbo].[tbl_lineas_solicitud] l ON l.Id = cl.LineaSolicitudId
             WHERE l.SolicitudId = s.Id),
           s.UpdatedAt) AS AutocosteadaAt
  INTO #candidatas
  FROM [dbo].[tbl_solicitudes] s
 WHERE s.Estado IN (N'Pendiente', N'EnCosteo')
   AND EXISTS (SELECT 1 FROM [dbo].[tbl_lineas_solicitud] l WHERE l.SolicitudId = s.Id)
   AND NOT EXISTS (SELECT 1 FROM [dbo].[tbl_lineas_solicitud] l
                    WHERE l.SolicitudId = s.Id AND l.EstadoLinea <> N'AutoResuelta');

DECLARE @candidatas int = (SELECT COUNT(*) FROM #candidatas), @actualizadas int;
PRINT CONCAT(N'Parte B: ', @candidatas, N' solicitudes pasarían a Autocosteada.');
SELECT * FROM #candidatas ORDER BY AutocosteadaAt;

IF @EjecutarParteB = 0
BEGIN
    PRINT N'Parte B: solo vista previa. Para aplicarla, poner @EjecutarParteB = 1 (después de desplegar S9-HU-23.3).';
    DROP TABLE #candidatas;
    RETURN;
END

BEGIN TRANSACTION;

UPDATE s
   SET s.Estado = N'Autocosteada',
       s.AutocosteadaAt = c.AutocosteadaAt,
       s.UpdatedAt = SYSDATETIMEOFFSET()
  FROM [dbo].[tbl_solicitudes] s
  JOIN #candidatas c ON c.Id = s.Id
 WHERE s.Estado IN (N'Pendiente', N'EnCosteo');   -- por si alguna cambió de estado mientras corría el script

SET @actualizadas = @@ROWCOUNT;
PRINT CONCAT(N'Parte B: ', @actualizadas, N' solicitudes pasaron a Autocosteada.');

COMMIT TRANSACTION;
DROP TABLE #candidatas;
GO
