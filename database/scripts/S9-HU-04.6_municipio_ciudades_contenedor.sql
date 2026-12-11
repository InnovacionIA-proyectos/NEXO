/*
  S9-HU-04.6 · Municipio de la ciudad de levante y de la de devolución del contenedor

  Dos columnas nuevas en tbl_lineas_solicitud, como ya lo tienen el origen y el destino de la ruta:
    - CiudadLevanteMunicipioId    int NULL  → tbl_municipios.Id
    - CiudadDevolucionMunicipioId int NULL  → tbl_municipios.Id
  Con ellas el costeo del tramo vacío usa el código DANE exacto del municipio en vez de buscar por nombre
  (RIONEGRO existe en Antioquia, id 85, y en Santander, id 911).

  ANTES de desplegar S9-HU-04.6. Solo agrega columnas, llaves foráneas e índices; no toca datos existentes
  (las líneas viejas quedan en NULL y siguen costeándose por nombre). Se puede correr varias veces sin error.

  Base: dbTarifario_Nexo_Pruebas ya las tiene (vacías). Hace falta crearlas en dbInformesAutomatizados_Pruebas.db_NEXO
        (la base de las pruebas del CI). Esquema [dbo]; si se aplica en otra base con otro esquema, reemplazar [dbo]
        por ese esquema.
*/

IF COL_LENGTH(N'[dbo].[tbl_lineas_solicitud]', N'CiudadLevanteMunicipioId') IS NULL
BEGIN
    ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD [CiudadLevanteMunicipioId] int NULL;
    PRINT N'CiudadLevanteMunicipioId creada.';
END
ELSE
    PRINT N'CiudadLevanteMunicipioId ya existía; no se cambió nada.';
GO

IF COL_LENGTH(N'[dbo].[tbl_lineas_solicitud]', N'CiudadDevolucionMunicipioId') IS NULL
BEGIN
    ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD [CiudadDevolucionMunicipioId] int NULL;
    PRINT N'CiudadDevolucionMunicipioId creada.';
END
ELSE
    PRINT N'CiudadDevolucionMunicipioId ya existía; no se cambió nada.';
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_lineas_solicitud_municipios_CiudadLevanteMunicipioId')
    ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD CONSTRAINT [FK_lineas_solicitud_municipios_CiudadLevanteMunicipioId]
        FOREIGN KEY ([CiudadLevanteMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_lineas_solicitud_municipios_CiudadDevolucionMunicipioId')
    ALTER TABLE [dbo].[tbl_lineas_solicitud] ADD CONSTRAINT [FK_lineas_solicitud_municipios_CiudadDevolucionMunicipioId]
        FOREIGN KEY ([CiudadDevolucionMunicipioId]) REFERENCES [dbo].[tbl_municipios] ([Id]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lineas_solicitud_CiudadLevanteMunicipioId' AND object_id = OBJECT_ID(N'[dbo].[tbl_lineas_solicitud]'))
    CREATE INDEX [IX_lineas_solicitud_CiudadLevanteMunicipioId] ON [dbo].[tbl_lineas_solicitud] ([CiudadLevanteMunicipioId]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_lineas_solicitud_CiudadDevolucionMunicipioId' AND object_id = OBJECT_ID(N'[dbo].[tbl_lineas_solicitud]'))
    CREATE INDEX [IX_lineas_solicitud_CiudadDevolucionMunicipioId] ON [dbo].[tbl_lineas_solicitud] ([CiudadDevolucionMunicipioId]);
GO
