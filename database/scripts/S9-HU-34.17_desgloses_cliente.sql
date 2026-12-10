/*
  S9-HU-34.17 · Desglose de columnas mezcladas guardado por cliente

  Lo que la persona confirma al desglosar los textos compuestos de una columna de un cliente
  («Turbo Hasta 4.5 ton» → vehículo 2L2 y peso 4500) y su explicación de cómo leerlos, para que el
  próximo archivo del cliente salga desglosado sin IA. Va por cliente y por campo (el campo de NEXO
  al que se mapeó la columna, por ejemplo tipoVehiculo).

  - tbl_desgloses_cliente: un texto confirmado por fila. Valores es un objeto JSON { clave: valor }
    con las claves de la ventana de desglose del front y los valores como texto.
  - tbl_instrucciones_desglose_cliente: la explicación de la persona, una por cliente y campo.

  ANTES de desplegar S9-HU-34.17. Solo crea tablas nuevas; no toca datos existentes.
  Se puede correr varias veces sin error.

  Base: dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación). Hace falta también en
        dbInformesAutomatizados_Pruebas.db_NEXO (la base de las pruebas del CI). Si se aplica en otra base
        con otro esquema, reemplazar [dbo] por ese esquema.
*/

IF OBJECT_ID(N'[dbo].[tbl_desgloses_cliente]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[tbl_desgloses_cliente] (
        [Id] uniqueidentifier NOT NULL,
        [ClienteId] uniqueidentifier NOT NULL,
        [Campo] nvarchar(50) NOT NULL,
        [Texto] nvarchar(150) NOT NULL,
        [TextoNormalizado] nvarchar(150) NOT NULL,
        [Valores] nvarchar(max) NOT NULL,
        [CreadoPor] uniqueidentifier NULL,
        [ActualizadoPor] uniqueidentifier NULL,
        [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_desgloses_cliente_CreatedAt] DEFAULT (sysdatetimeoffset()),
        [UpdatedAt] datetimeoffset NULL
        , CONSTRAINT [PK_desgloses_cliente] PRIMARY KEY ([Id])
        , CONSTRAINT [CK_desgloses_cliente_Valores] CHECK (ISJSON([Valores]) = 1)
        , CONSTRAINT [FK_desgloses_cliente_clientes_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [dbo].[tbl_clientes] ([Id])
    );
    CREATE UNIQUE INDEX [IX_desgloses_cliente_Texto] ON [dbo].[tbl_desgloses_cliente] ([ClienteId], [Campo], [TextoNormalizado]);
    PRINT N'tbl_desgloses_cliente creada.';
END
ELSE
    PRINT N'tbl_desgloses_cliente ya existía; no se cambió nada.';
GO

IF OBJECT_ID(N'[dbo].[tbl_instrucciones_desglose_cliente]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[tbl_instrucciones_desglose_cliente] (
        [Id] uniqueidentifier NOT NULL,
        [ClienteId] uniqueidentifier NOT NULL,
        [Campo] nvarchar(50) NOT NULL,
        [Instrucciones] nvarchar(4000) NOT NULL,
        [CreadoPor] uniqueidentifier NULL,
        [ActualizadoPor] uniqueidentifier NULL,
        [CreatedAt] datetimeoffset NOT NULL CONSTRAINT [DF_instrucciones_desglose_cliente_CreatedAt] DEFAULT (sysdatetimeoffset()),
        [UpdatedAt] datetimeoffset NULL
        , CONSTRAINT [PK_instrucciones_desglose_cliente] PRIMARY KEY ([Id])
        , CONSTRAINT [FK_instrucciones_desglose_cliente_clientes_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [dbo].[tbl_clientes] ([Id])
    );
    CREATE UNIQUE INDEX [IX_instrucciones_desglose_cliente_Campo] ON [dbo].[tbl_instrucciones_desglose_cliente] ([ClienteId], [Campo]);
    PRINT N'tbl_instrucciones_desglose_cliente creada.';
END
ELSE
    PRINT N'tbl_instrucciones_desglose_cliente ya existía; no se cambió nada.';
GO
