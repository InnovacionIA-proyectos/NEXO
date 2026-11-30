/*
  S9-HU-15.12 · Servicios conexos ligados a nuestros municipios · parte 1 (issue #484)

  Hoy cada servicio conexo sabe su ciudad solo como texto («MEDELLIN»), mientras las líneas guardan el id del
  municipio. Esta parte le da a los conexos el mismo id, para que el backend los busque por municipio (S9-HU-15.13).

  Parte A · columnas OrigenMunicipioId y DestinoMunicipioId (aceptan vacío), con llave foránea a tbl_municipios e
    índice. Vacías significan «sin municipio» (por ejemplo, el precinto, cuya ruta es un tipo y no una ciudad).
  Parte B · quita los datos de prueba: borra «Almacenamiento Pereira» y «Almacenamiento Armenia» (creadas el
    17-nov-2026, ninguna cotización las usa) y devuelve «Almacenamiento Medellín» a $36.486,52, como en el seeder.
  Parte C · liga a su municipio las 8 tarifas de almacenamiento por ciudad y las 21 de ITR (por la ciudad del
    puerto). «Eje Cafetero» no se liga aquí: es un servicio de región y lleva sus zonas SAP en
    tbl_servicios_conexos_zonas (S9-HU-15.12_regiones_por_zona_sap.sql). La primera versión de este script lo
    partía en 16 filas con el mismo precio, una por municipio; eso se corrigió el 27-nov-2026.

  Pendiente para la parte 2 (con negocio): las rutas de acompañamiento.

  Base: se puede correr completo en dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación) y en
        dbInformesAutomatizados_Pruebas, esquema [db_NEXO] (la de las pruebas del CI; reemplazar [dbo] por
        [db_NEXO]). La parte B no encuentra nada en el CI, y las filas de prueba propias del CI no se tocan.
        Solo toca lo que difiere, así que se puede repetir.
*/

SET XACT_ABORT ON;

------------------------------------------------------------------------------------------------
-- Parte A · columnas, llaves foráneas e índices
------------------------------------------------------------------------------------------------
IF COL_LENGTH(N'[dbo].[tbl_servicios_conexos]', N'OrigenMunicipioId') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos] ADD [OrigenMunicipioId] int NULL;
IF COL_LENGTH(N'[dbo].[tbl_servicios_conexos]', N'DestinoMunicipioId') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos] ADD [DestinoMunicipioId] int NULL;
GO

IF OBJECT_ID(N'[dbo].[FK_servicios_conexos_municipios_OrigenMunicipioId]', N'F') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos] ADD CONSTRAINT [FK_servicios_conexos_municipios_OrigenMunicipioId]
        FOREIGN KEY ([OrigenMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
IF OBJECT_ID(N'[dbo].[FK_servicios_conexos_municipios_DestinoMunicipioId]', N'F') IS NULL
    ALTER TABLE [dbo].[tbl_servicios_conexos] ADD CONSTRAINT [FK_servicios_conexos_municipios_DestinoMunicipioId]
        FOREIGN KEY ([DestinoMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[tbl_servicios_conexos]') AND name = N'IX_servicios_conexos_OrigenMunicipioId')
    CREATE INDEX [IX_servicios_conexos_OrigenMunicipioId] ON [dbo].[tbl_servicios_conexos] ([OrigenMunicipioId]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[tbl_servicios_conexos]') AND name = N'IX_servicios_conexos_DestinoMunicipioId')
    CREATE INDEX [IX_servicios_conexos_DestinoMunicipioId] ON [dbo].[tbl_servicios_conexos] ([DestinoMunicipioId]);
PRINT N'Parte A: columnas, llaves foráneas e índices listos.';
GO

------------------------------------------------------------------------------------------------
-- Parte B · datos de prueba
------------------------------------------------------------------------------------------------
SET XACT_ABORT ON;
DECLARE @borradas int, @medellin int;
BEGIN TRANSACTION;
DELETE s FROM [dbo].[tbl_servicios_conexos] s
 WHERE s.Id IN ('520ffed0-1fe1-46b8-b5e2-1b0417efc58d', '78f8a5f9-61f2-4264-b38c-58a76d384a1c')
   AND NOT EXISTS (SELECT 1 FROM [dbo].[tbl_cotizacion_conexos] c WHERE c.ServicioConexoId = s.Id);
SET @borradas = @@ROWCOUNT;
UPDATE [dbo].[tbl_servicios_conexos]
   SET CostoUnitario = 36486.52, UpdatedAt = SYSDATETIMEOFFSET()
 WHERE Id = '7e914379-43c3-4e57-9504-9007d2403208' AND CostoUnitario <> 36486.52;
SET @medellin = @@ROWCOUNT;
COMMIT TRANSACTION;
PRINT CONCAT(N'Parte B: ', @borradas, N' tarifas de prueba borradas; Medellín corregido: ', @medellin, N' (0 si ya estaba).');
GO

------------------------------------------------------------------------------------------------
-- Parte C · municipio de cada tarifa
------------------------------------------------------------------------------------------------
SET XACT_ABORT ON;
DECLARE @ciudades TABLE (Origen nvarchar(150) PRIMARY KEY, MunicipioId int NOT NULL);
INSERT INTO @ciudades VALUES
    (N'CALI', 1006),
    (N'MEDELLIN', 1),
    (N'BOGOTA, D.C.', 149),
    (N'CARTAGENA DE INDIAS', 150),
    (N'BARRANQUILLA', 126),
    (N'BUENAVENTURA', 1012),
    (N'GIRARDOTA', 51),
    (N'BUCARAMANGA', 846);

DECLARE @ligadas int;

BEGIN TRANSACTION;
-- Almacenamiento por ciudad e ITR (la ciudad del puerto)
UPDATE s SET s.OrigenMunicipioId = c.MunicipioId, s.UpdatedAt = SYSDATETIMEOFFSET()
  FROM [dbo].[tbl_servicios_conexos] s
  JOIN @ciudades c ON c.Origen = s.Origen
 WHERE s.TipoServicio IN (N'Almacenamiento', N'ITR')
   AND ISNULL(s.OrigenMunicipioId, -1) <> c.MunicipioId;
SET @ligadas = @@ROWCOUNT;
COMMIT TRANSACTION;
PRINT CONCAT(N'Parte C: ', @ligadas, N' tarifas de almacenamiento e ITR ligadas (0 si ya estaban).');

-- Comprobaciones
SELECT TipoServicio, COUNT(*) AS Tarifas, SUM(CASE WHEN OrigenMunicipioId IS NOT NULL THEN 1 ELSE 0 END) AS ConMunicipio
  FROM [dbo].[tbl_servicios_conexos]
 WHERE TipoServicio IN (N'Almacenamiento', N'ITR')
 GROUP BY TipoServicio;                       -- esperado en la base de la app: Almacenamiento 8 de 9 (Eje Cafetero va por zonas), ITR 21/21
SELECT s.Origen, m.Municipio, m.Departamento, s.CostoUnitario
  FROM [dbo].[tbl_servicios_conexos] s
  LEFT JOIN [dbo].[tbl_municipios] m ON m.Id = s.OrigenMunicipioId
 WHERE s.TipoServicio = N'Almacenamiento'
 ORDER BY s.Origen;
GO
