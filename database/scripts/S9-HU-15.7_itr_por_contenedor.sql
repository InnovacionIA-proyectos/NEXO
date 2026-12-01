/*
  S9-HU-15.7 · Los ITR pasan a «Por contenedor» (issue #470)

  El negocio cobra el ITR por contenedor, no por estiba. Este script cambia la unidad de los ITR
  de tbl_servicios_conexos. Almacenamiento sigue «Por estiba» y los demás servicios no cambian.
  Solo es texto: ningún cálculo depende de la unidad y las cotizaciones no guardan copia de ella.

  Se puede correr varias veces: solo toca los ITR que todavía no tienen «Por contenedor».
  Mientras el front no cambie (S9-HU-15.9), editar un ITR en la Biblioteca puede devolverlo a
  «Por estiba»; si pasa, se vuelve a correr este script.

  Base: dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación).
        Si se aplica en otra base con otro esquema, reemplazar [dbo] por ese esquema.
*/

-- Vista previa: unidades actuales de ITR y Almacenamiento.
SELECT TipoServicio, Unidad, COUNT(*) AS Servicios
  FROM [dbo].[tbl_servicios_conexos]
 WHERE TipoServicio IN (N'ITR', N'Almacenamiento')
 GROUP BY TipoServicio, Unidad
 ORDER BY TipoServicio, Unidad;

DECLARE @actualizados int;

BEGIN TRANSACTION;

UPDATE [dbo].[tbl_servicios_conexos]
   SET Unidad = N'Por contenedor',
       UpdatedAt = SYSDATETIMEOFFSET()
 WHERE TipoServicio = N'ITR'
   AND Unidad <> N'Por contenedor';

SET @actualizados = @@ROWCOUNT;
PRINT CONCAT(N'ITR pasados a «Por contenedor»: ', @actualizados, N'.');

COMMIT TRANSACTION;

-- Resultado: los ITR con «Por contenedor» y Almacenamiento con «Por estiba».
SELECT TipoServicio, Unidad, COUNT(*) AS Servicios
  FROM [dbo].[tbl_servicios_conexos]
 WHERE TipoServicio IN (N'ITR', N'Almacenamiento')
 GROUP BY TipoServicio, Unidad
 ORDER BY TipoServicio, Unidad;
GO
