/*
  S9-HU-20.8 · Nombre del comercial en las solicitudes (issue #475)

  La Mesa y la Bandeja van a mostrar quién pidió cada solicitud. El nombre se guarda en la
  solicitud tal como estaba al crearla: lo envía Cotifly o, si no viene, el del usuario autenticado
  (S9-HU-20.9). Este script prepara la base y llena las solicitudes que ya existen.

  Parte A · agrega la columna NombreComercial. Se puede correr varias veces sin error.

  Parte B · llena NombreComercial en las solicitudes que lo tienen vacío, con el nombre de quien
    las creó (tbl_usuarios.Nombre según CreadoPor; Nombre ya trae el usuario cuando no hay nombre
    completo). Solo toca las vacías, así que se puede repetir.
    Se puede correr ya: el backend de hoy ignora la columna. Hay que correrla otra vez después de
    desplegar S9-HU-20.9, para las solicitudes que se creen mientras tanto.

  Base: dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación): partes A y B.
        dbInformesAutomatizados_Pruebas, esquema [db_NEXO] (base de las pruebas del CI): solo la
        parte A, para que tenga la misma estructura. Reemplazar [dbo] por [db_NEXO].
*/

------------------------------------------------------------------------------------------------
-- Parte A · columna NombreComercial
------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'[dbo].[tbl_solicitudes]', N'NombreComercial') IS NULL
BEGIN
    ALTER TABLE [dbo].[tbl_solicitudes] ADD [NombreComercial] nvarchar(200) NULL;
    PRINT N'Parte A: columna NombreComercial agregada.';
END
ELSE
    PRINT N'Parte A: la columna NombreComercial ya existía; no se cambió nada.';
GO

------------------------------------------------------------------------------------------------
-- Parte B · nombre del comercial en las solicitudes que lo tienen vacío
------------------------------------------------------------------------------------------------
-- Vista previa: cuántas están vacías y qué nombre recibiría cada creador.
SELECT u.Nombre AS NombreComercial, COUNT(*) AS Solicitudes
  FROM [dbo].[tbl_solicitudes] s
  JOIN [dbo].[tbl_usuarios] u ON u.Id = s.CreadoPor
 WHERE s.NombreComercial IS NULL
 GROUP BY u.Nombre
 ORDER BY Solicitudes DESC;

DECLARE @llenadas int;

BEGIN TRANSACTION;

UPDATE s
   SET s.NombreComercial = LEFT(LTRIM(RTRIM(u.Nombre)), 200)
  FROM [dbo].[tbl_solicitudes] s
  JOIN [dbo].[tbl_usuarios] u ON u.Id = s.CreadoPor
 WHERE s.NombreComercial IS NULL
   AND NULLIF(LTRIM(RTRIM(u.Nombre)), N'') IS NOT NULL;

SET @llenadas = @@ROWCOUNT;
PRINT CONCAT(N'Parte B: ', @llenadas, N' solicitudes quedaron con el nombre del comercial.');

COMMIT TRANSACTION;

-- Resultado: debe quedar en 0 (salvo una solicitud cuyo creador no tenga nombre).
SELECT COUNT(*) AS SolicitudesSinNombre
  FROM [dbo].[tbl_solicitudes]
 WHERE NombreComercial IS NULL;
GO
