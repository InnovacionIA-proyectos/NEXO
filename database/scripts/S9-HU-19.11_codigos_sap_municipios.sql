/*
  S9-HU-19.11 · Catálogo de municipios: corregir los códigos SAP y las zonas de tarificación (issue #492)

  Cada municipio guarda el código ZC_ con que SAP nombra su ubicación en el Tarifario (NombreTarifasPlaza) y la zona
  ZTC_ a la que pertenece (ZonaTarificacion). Muchos códigos se habían asignado por «contiene» y quedaron en el
  municipio equivocado (Iza tenía el de Manizales; Socotá, el de Cota). Este script deja cada código en su municipio.

  Cómo se calcularon (2026-11-26, contra dbSolucionesTI de producción, solo lectura):
    - Códigos: los ZC_ de tblSAPTarifas, tblSAPTarifasLog y tblZonasTarificacionRelacion (575).
    - Cruce exacto con tblSAPDANE (cabecera municipal): el nombre completo del código contra NOMBREMOSTRAR o
      NOMBREMUNICIPIO, y el departamento cuando el código lo trae («ZC_ARMENIA (QUI)»). Nunca «contiene».
      Antes se expanden abreviaturas de SAP: S = San/Santa, STA, STO, PTO = Puerto, NVA = Nueva. Cruzaron 533.
    - Los 42 restantes los decidió Sara uno por uno: database/seeder/municipios_revision_codigos_sap.csv.
    - Un código va a un solo municipio y un municipio tiene un solo código.
    - ZonaTarificacion sale del código ya corregido y de tblZonasTarificacionRelacion (127 relaciones, 23 zonas).

  Parte A · agrega 3 corregimientos con movimiento comercial como fila propia (igual que Doradal o Bolombolo):
    Mingueo, Nueva Colonia y Zaragoza (Valle). Con Id fijo, para que sea el mismo en todas las bases y en el seeder.
  Parte B · corrige 200 municipios (código, zona o los dos). Solo toca los que difieren, así que se puede repetir.

  Base: dbTarifario_Nexo_Pruebas, esquema [dbo] (la que usa la aplicación) y dbInformesAutomatizados_Pruebas, esquema
        [db_NEXO] (la de las pruebas del CI): partes A y B en las dos. Para el CI, reemplazar [dbo] por [db_NEXO].
  Ojo: el backend guarda los municipios en caché 1 hora. Después de correrlo, reiniciar el backend o esperar 1 hora.
*/

SET XACT_ABORT ON;

------------------------------------------------------------------------------------------------
-- Parte A · corregimientos nuevos
------------------------------------------------------------------------------------------------
DECLARE @nuevas TABLE (Id int, CodigoDane nvarchar(20), Municipio nvarchar(150), Departamento nvarchar(150), Pais nvarchar(2),
                       NombreTarifasPlaza nvarchar(60), ZonaTarificacion nvarchar(60));
INSERT INTO @nuevas VALUES
    (3805, N'44090003', N'MINGUEO', N'LA GUAJIRA', N'CO', N'ZC_MINGUEO', NULL),
    (3806, N'05837002', N'NUEVA COLONIA', N'ANTIOQUIA', N'CO', N'ZC_NVA COLONIA (ANT)', N'ZTC_URABA_ANT'),
    (3807, N'76109078', N'ZARAGOZA', N'VALLE DEL CAUCA', N'CO', N'ZC_ZARAGOZA (VAC)', NULL);

BEGIN TRANSACTION;
SET IDENTITY_INSERT [dbo].[tbl_municipios] ON;
INSERT INTO [dbo].[tbl_municipios] (Id, CodigoDane, Municipio, Departamento, Pais, NombreTarifasPlaza, ZonaTarificacion)
SELECT n.Id, n.CodigoDane, n.Municipio, n.Departamento, n.Pais, n.NombreTarifasPlaza, n.ZonaTarificacion
  FROM @nuevas n
 WHERE NOT EXISTS (SELECT 1 FROM [dbo].[tbl_municipios] m WHERE m.CodigoDane = n.CodigoDane AND m.Pais = n.Pais);
DECLARE @insertadas int = @@ROWCOUNT;
SET IDENTITY_INSERT [dbo].[tbl_municipios] OFF;
COMMIT TRANSACTION;
PRINT CONCAT(N'Parte A: ', @insertadas, N' corregimientos agregados (0 si ya estaban).');
GO

------------------------------------------------------------------------------------------------
-- Parte B · código SAP y zona de cada municipio
------------------------------------------------------------------------------------------------
SET XACT_ABORT ON;
DECLARE @correccion TABLE (Id int PRIMARY KEY, NombreTarifasPlaza nvarchar(60), ZonaTarificacion nvarchar(60));
INSERT INTO @correccion VALUES
    (12, NULL, NULL), -- Anza (Antioquia): antes ZC_ARANZAZU
    (19, N'ZC_BELLO', N'ZTC_VABURRA'), -- Bello (Antioquia): antes ZC_MONTEBELLO
    (23, NULL, NULL), -- Briceno (Antioquia): antes ZC_BRICENO (BOY)
    (26, NULL, NULL), -- Caicedo (Antioquia): antes ZC_PTO CAICEDO
    (32, N'ZC_CAREPA', N'ZTC_URABA_ANT'), -- Carepa (Antioquia): antes sin código
    (33, N'ZC_CARMEN DE VIBORAL', N'ZTC_ORIENTE_ANT'), -- El Carmen De Viboral (Antioquia): antes sin código
    (43, N'ZC_DON MATIAS', NULL), -- Donmatias (Antioquia): antes sin código
    (53, N'ZC_GRANADA (ANT)', NULL), -- Granada (Antioquia): antes ZC_GRANADA (CUN)
    (63, N'ZC_LA CEJA', N'ZTC_ORIENTE_ANT'), -- La Ceja (Antioquia): antes sin código
    (66, N'ZC_LA UNION (ANT)', N'ZTC_ORIENTE_ANT'), -- La Union (Antioquia): antes ZC_LA UNION (VAC)
    (69, N'ZC_MARINILLA', N'ZTC_ORIENTE_ANT'), -- Marinilla (Antioquia): antes sin código
    (73, NULL, NULL), -- Narino (Antioquia): antes ZC_NARINO (CUN)
    (77, N'ZC_PENOL (ANT)', NULL), -- Penol (Antioquia): antes sin código
    (84, N'ZC_RETIRO', N'ZTC_ORIENTE_ANT'), -- Retiro (Antioquia): antes sin código
    (86, NULL, NULL), -- Sabanalarga (Antioquia): antes ZC_SABANALARGA (CAS)
    (88, N'ZC_SALGAR', NULL), -- Salgar (Antioquia): antes ZC_PTO SALGAR
    (89, N'ZC_SAN A DE CUERQUIA', NULL), -- San Andres De Cuerquia (Antioquia): antes sin código
    (90, N'ZC_SAN CARLOS (ANT)', NULL), -- San Carlos (Antioquia): antes ZC_SAN CARLOS GUAROA
    (91, NULL, NULL), -- San Francisco (Antioquia): antes ZC_S FRANCISCO (PUT)
    (93, N'ZC_S J DE LA MONTANA', NULL), -- San Jose De La Montana (Antioquia): antes ZC_SAN JOSE
    (95, NULL, NULL), -- San Luis (Antioquia): antes ZC_S LUIS PALENQUE
    (96, N'ZC_S P LOS MILAGROS', NULL), -- San Pedro De Los Milagros (Antioquia): antes sin código
    (100, N'ZC_SAN VICENTE (ANT)', N'ZTC_ORIENTE_ANT'), -- San Vicente Ferrer (Antioquia): antes sin código
    (104, N'ZC_EL SANTUARIO', N'ZTC_ORIENTE_ANT'), -- El Santuario (Antioquia): antes ZC_SANTUARIO
    (129, N'ZC_CANDELARIA (ATL)', NULL), -- Candelaria (Atlantico): antes ZC_CANDELARIA (VAC)
    (139, N'ZC_PTOCOLOMBIA (ATL)', NULL), -- Puerto Colombia (Atlantico): antes sin código
    (142, N'ZC_SABANALARGA (ATL)', NULL), -- Sabanalarga (Atlantico): antes ZC_SABANALARGA (CAS)
    (150, N'ZC_CARTAGENA (BOL)', N'ZTC_CARTAGENA'), -- Cartagena De Indias (Bolivar): antes sin código
    (151, NULL, NULL), -- Achi (Bolivar): antes ZC_AGUACHICA
    (163, N'ZC_EL GUAMO', NULL), -- El Guamo (Bolivar): antes ZC_GUAMO
    (180, N'ZC_SAN JACINTO (BOL)', NULL), -- San Jacinto (Bolivar): antes ZC_SAN JACINTO CAUCA
    (181, N'ZC_SAN JACINTO CAUCA', NULL), -- San Jacinto Del Cauca (Bolivar): antes sin código
    (186, N'ZC_SANTA ROSA (BOL)', NULL), -- Santa Rosa (Bolivar): antes ZC_S ROSA DE OSOS
    (194, N'ZC_VILLANUEVA (BOL)', NULL), -- Villanueva (Bolivar): antes ZC_VILLANUEVA (CAS)
    (200, N'ZC_BELEN (BOY)', NULL), -- Belen (Boyaca): antes ZC_BELEN ANDAQUIES
    (204, N'ZC_BOYACA', NULL), -- Boyaca (Boyaca): antes ZC_PTO BOYACA
    (208, NULL, NULL), -- Caldas (Boyaca): antes ZC_CALDAS (ANT)
    (220, N'ZC_CORRALES', N'ZTC_DUITAMA'), -- Corrales (Boyaca): antes sin código
    (230, N'ZC_FIRAVITOBA', N'ZTC_DUITAMA'), -- Firavitoba (Boyaca): antes sin código
    (239, NULL, NULL), -- Iza (Boyaca): antes ZC_MANIZALES
    (241, NULL, NULL), -- Jerico (Boyaca): antes ZC_JERICO (ANT)
    (244, NULL, NULL), -- La Victoria (Boyaca): antes ZC_LA VICTORIA (VAC)
    (265, NULL, NULL), -- Paya (Boyaca): antes ZC_POPAYAN
    (285, N'ZC_S ROSA DE VITERBO', N'ZTC_DUITAMA'), -- Santa Rosa De Viterbo (Boyaca): antes ZC_VITERBO
    (291, NULL, NULL), -- Socota (Boyaca): antes ZC_COTA
    (294, N'ZC_SOMONDOCO', NULL), -- Somondoco (Boyaca): antes sin código
    (295, NULL, NULL), -- Sora (Boyaca): antes ZC_SORACA (BOY)
    (299, N'ZC_SUTAMARCHAN', NULL), -- Sutamarchan (Boyaca): antes sin código
    (304, N'ZC_TIBASOSA', N'ZTC_DUITAMA'), -- Tibasosa (Boyaca): antes sin código
    (314, NULL, NULL), -- Tutaza (Boyaca): antes ZC_TUTA
    (319, N'ZC_MANIZALES', N'ZTC_MANIZALES'), -- Manizales (Caldas): antes ZC_MANI
    (335, N'ZC_PALESTINA (CAL)', N'ZTC_MANIZALES'), -- Palestina (Caldas): antes sin código
    (336, N'ZC_PENSILVANIA', NULL), -- Pensilvania (Caldas): antes ZC_SILVANIA
    (339, N'ZC_SALAMINA (CAL)', NULL), -- Salamina (Caldas): antes ZC_SALAMINA (MAG)
    (341, N'ZC_SAN JOSE', NULL), -- San Jose (Caldas): antes ZC_SAN JOSE DE URE
    (343, NULL, NULL), -- Victoria (Caldas): antes ZC_LA VICTORIA (VAC)
    (347, NULL, NULL), -- Albania (Caqueta): antes ZC_ALBANIA (LAG)
    (348, N'ZC_BELEN ANDAQUIES', NULL), -- Belen De Los Andaquies (Caqueta): antes sin código
    (356, N'ZC_PTO RICO (CAQ)', NULL), -- Puerto Rico (Caqueta): antes ZC_PTO RICO (MET)
    (357, NULL, NULL), -- San Jose Del Fragua (Caqueta): antes ZC_SAN JOSE
    (358, N'ZC_S VICENTE CAGUAN', NULL), -- San Vicente Del Caguan (Caqueta): antes sin código
    (361, NULL, NULL), -- Valparaiso (Caqueta): antes ZC_VALPARAISO (ANT)
    (365, NULL, NULL), -- Balboa (Cauca): antes ZC_BALBOA (RIS)
    (366, NULL, NULL), -- Bolivar (Cauca): antes ZC_CARMEN DE BOLIVAR
    (373, NULL, NULL), -- Florencia (Cauca): antes ZC_FLORENCIA (CAQ)
    (374, N'ZC_GUACHENE', N'ZTC_CALOTO'), -- Guachene (Cauca): antes sin código
    (379, NULL, NULL), -- La Vega (Cauca): antes ZC_LA VEGA (CUN)
    (382, N'ZC_MIRANDA', N'ZTC_CALOTO'), -- Miranda (Cauca): antes sin código
    (384, N'ZC_PADILLA', N'ZTC_CALOTO'), -- Padilla (Cauca): antes sin código
    (394, NULL, NULL), -- Santa Rosa (Cauca): antes ZC_S ROSA DE OSOS
    (419, N'ZC_MANAURE (CES)', NULL), -- Manaure Balcon Del Cesar (Cesar): antes sin código
    (422, NULL, NULL), -- Pueblo Bello (Cesar): antes ZC_BELLO
    (426, N'ZC_SAN DIEGO', NULL), -- San Diego (Cesar): antes ZC_V SAN DIEGO UBATE
    (427, N'ZC_SAN MARTIN (CES)', NULL), -- San Martin (Cesar): antes ZC_SAN MARTIN (MET)
    (441, N'ZC_MOMIL', NULL), -- Momil (Cordoba): antes sin código
    (447, N'ZC_PTO LIBERTADOR', NULL), -- Puerto Libertador (Cordoba): antes ZC_TADO
    (452, N'ZC_SAN B DEL VIENTO', NULL), -- San Bernardo Del Viento (Cordoba): antes sin código
    (453, N'ZC_SAN CARLOS (COR)', N'ZTC_MONTERIA'), -- San Carlos (Cordoba): antes ZC_SAN CARLOS GUAROA
    (460, N'ZC_ALBAN (CUN)', NULL), -- Alban (Cundinamarca): antes ZC_ALBANIA (LAG)
    (463, N'ZC_ARBELAEZ', NULL), -- Arbelaez (Cundinamarca): antes sin código
    (474, N'ZC_CHIA', N'ZTC_NORTE_BOGOTA'), -- Chia (Cundinamarca): antes ZC_NUNCHIA
    (478, N'ZC_COGUA', N'ZTC_NORTE_BOGOTA'), -- Cogua (Cundinamarca): antes sin código
    (479, N'ZC_COTA', N'ZTC_BOGOTA'), -- Cota (Cundinamarca): antes ZC_CACOTA
    (483, N'ZC_EL ROSAL', N'ZTC_BOGOTA'), -- El Rosal (Cundinamarca): antes sin código
    (493, NULL, NULL), -- Gama (Cundinamarca): antes ZC_GAMARRA
    (504, NULL, NULL), -- Jerusalen (Cundinamarca): antes ZC_JERUSALEN SONSON
    (518, N'ZC_NEMOCON', N'ZTC_NORTE_BOGOTA'), -- Nemocon (Cundinamarca): antes sin código
    (520, N'ZC_NIMAIMA', NULL), -- Nimaima (Cundinamarca): antes sin código
    (522, NULL, NULL), -- Venecia (Cundinamarca): antes ZC_VENECIA (ANT)
    (535, N'ZC_SAN A TEQUENDAMA', NULL), -- San Antonio Del Tequendama (Cundinamarca): antes sin código
    (538, N'ZC_S FRANCISCO (CUN)', NULL), -- San Francisco (Cundinamarca): antes ZC_S FRANCISCO (PUT)
    (542, N'ZC_SIBATE', N'ZTC_BOGOTA'), -- Sibate (Cundinamarca): antes sin código
    (551, NULL, NULL), -- Sutatausa (Cundinamarca): antes ZC_TAUSA
    (552, N'ZC_TABIO', N'ZTC_NORTE_BOGOTA'), -- Tabio (Cundinamarca): antes sin código
    (558, N'ZC_TOCAIMA', NULL), -- Tocaima (Cundinamarca): antes ZC_TOCA
    (559, N'ZC_TOCANCIPA', N'ZTC_NORTE_BOGOTA'), -- Tocancipa (Cundinamarca): antes ZC_TOCA
    (563, N'ZC_V SAN DIEGO UBATE', NULL), -- Villa De San Diego De Ubate (Cundinamarca): antes ZC_SAN DIEGO
    (571, N'ZC_VIOTA', NULL), -- Viota (Cundinamarca): antes sin código
    (578, NULL, NULL), -- Atrato (Choco): antes ZC_CARMEN DE ATRATO
    (595, N'ZC_NOVITA', NULL), -- Novita (Choco): antes sin código
    (599, N'ZC_RIOSUCIO (CHO)', NULL), -- Riosucio (Choco): antes ZC_RIOSUCIO (CAL)
    (600, NULL, NULL), -- San Jose Del Palmar (Choco): antes ZC_SAN JOSE
    (602, N'ZC_TADO', NULL), -- Tado (Choco): antes ZC_APARTADO
    (612, N'ZC_CAMPOALEGRE', N'ZTC_NEIVA'), -- Campoalegre (Huila): antes sin código
    (613, NULL, NULL), -- Colombia (Huila): antes ZC_PTOCOLOMBIA (ATL)
    (615, N'ZC_GARZON', NULL), -- Garzon (Huila): antes ZC_VILLAGARZON
    (617, N'ZC_GUADALUPE (HUI)', NULL), -- Guadalupe (Huila): antes ZC_GUADALUPE (ANT)
    (623, NULL, NULL), -- Nataga (Huila): antes ZC_NATAGAIMA
    (628, NULL, NULL), -- Pital (Huila): antes ZC_PITALITO (HUI)
    (633, NULL, NULL), -- Santa Maria (Huila): antes ZC_SANTA MARIA (BOY)
    (637, N'ZC_TELLO', N'ZTC_NEIVA'), -- Tello (Huila): antes sin código
    (656, N'ZC_VILLANUEVA (LAG)', NULL), -- Villanueva (La Guajira): antes ZC_VILLANUEVA (CAS)
    (662, N'ZC_CHIBOLO', NULL), -- Chivolo (Magdalena): antes sin código
    (664, NULL, NULL), -- Concordia (Magdalena): antes ZC_CONCORDIA (ANT)
    (669, NULL, NULL), -- Guamal (Magdalena): antes ZC_GUAMAL (MET)
    (679, N'ZC_S SEB BUENAVISTA', NULL), -- San Sebastian De Buenavista (Magdalena): antes sin código
    (683, N'ZC_SITIONUEVO', N'ZTC_BARRANQUILLA'), -- Sitionuevo (Magdalena): antes sin código
    (687, N'ZC_VILLAVICENCIO', N'ZTC_VILLAVICENCIO'), -- Villavicencio (Meta): antes ZC_VILLAVICENCIO
    (688, N'ZC_ACACIAS', N'ZTC_VILLAVICENCIO'), -- Acacias (Meta): antes ZC_ACACIAS
    (693, N'ZC_CUMARAL', N'ZTC_VILLAVICENCIO'), -- Cumaral (Meta): antes ZC_CUMARAL
    (698, N'ZC_GRANADA (MET)', NULL), -- Granada (Meta): antes ZC_GRANADA (CUN)
    (710, N'ZC_RESTREPO (MET)', N'ZTC_VILLAVICENCIO'), -- Restrepo (Meta): antes ZC_RESTREPO (MET)
    (711, N'ZC_SAN CARLOS GUAROA', NULL), -- San Carlos De Guaroa (Meta): antes sin código
    (717, NULL, NULL), -- Alban (Narino): antes ZC_ALBANIA (LAG)
    (718, NULL, NULL), -- Aldana (Narino): antes ZC_SALDANA
    (722, N'ZC_BELEN (NAR)', NULL), -- Belen (Narino): antes ZC_BELEN ANDAQUIES
    (727, NULL, NULL), -- Cordoba (Narino): antes ZC_CORDOBA (BOL)
    (734, NULL, NULL), -- El Rosario (Narino): antes ZC_VILLA DEL ROSARIO
    (748, NULL, NULL), -- La Union (Narino): antes ZC_LA UNION (VAC)
    (751, NULL, NULL), -- Los Andes (Narino): antes ZC_ANDES
    (754, NULL, NULL), -- Mosquera (Narino): antes ZC_MOSQUERA (CUN)
    (755, NULL, NULL), -- Narino (Narino): antes ZC_NARINO (CUN)
    (764, NULL, NULL), -- Ricaurte (Narino): antes ZC_RICAURTE (CUN)
    (766, N'ZC_SAMANIEGO', NULL), -- Samaniego (Narino): antes ZC_MANI
    (771, NULL, NULL), -- San Pedro De Cartago (Narino): antes ZC_CARTAGO
    (772, NULL, NULL), -- Santa Barbara (Narino): antes ZC_S BARBARA (ANT)
    (777, N'ZC_SAN ANDRES TUMACO', NULL), -- San Andres De Tumaco (Narino): antes sin código
    (783, N'ZC_BOCHALEMA', N'ZTC_CUCUTA'), -- Bochalema (Norte De Santander): antes sin código
    (787, N'ZC_CHINACOTA', N'ZTC_CUCUTA'), -- Chinacota (Norte De Santander): antes ZC_COTA
    (794, N'ZC_EL ZULIA', N'ZTC_CUCUTA'), -- El Zulia (Norte De Santander): antes sin código
    (810, NULL, NULL), -- San Calixto (Norte De Santander): antes ZC_CALI
    (811, N'ZC_S CAYETANO (NSA)', N'ZTC_CUCUTA'), -- San Cayetano (Norte De Santander): antes sin código
    (812, NULL, NULL), -- Santiago (Norte De Santander): antes ZC_SANTIAGO DE TOLU
    (817, NULL, NULL), -- Toledo (Norte De Santander): antes ZC_TOLEDO (ANT)
    (820, N'ZC_ARMENIA (QUI)', N'ZTC_ARMENIA'), -- Armenia (Quindio): antes ZC_ARMENIA (ANT)
    (822, N'ZC_CALARCA', N'ZTC_ARMENIA'), -- Calarca (Quindio): antes sin código
    (823, N'ZC_CIRCASIA', N'ZTC_ARMENIA'), -- Circasia (Quindio): antes sin código
    (824, NULL, NULL), -- Cordoba (Quindio): antes ZC_CORDOBA (BOL)
    (825, N'ZC_FILANDIA', N'ZTC_ARMENIA'), -- Filandia (Quindio): antes sin código
    (828, N'ZC_MONTENEGRO', N'ZTC_ARMENIA'), -- Montenegro (Quindio): antes sin código
    (830, N'ZC_QUIMBAYA', N'ZTC_ARMENIA'), -- Quimbaya (Quindio): antes sin código
    (831, N'ZC_SALENTO', N'ZTC_ARMENIA'), -- Salento (Quindio): antes sin código
    (839, N'ZC_LA VIRGINIA', N'ZTC_PEREIRA'), -- La Virginia (Risaralda): antes ZC_LA VIRGINIA
    (847, NULL, NULL), -- Aguada (Santander): antes ZC_AGUADAS (CAL)
    (848, NULL, NULL), -- Albania (Santander): antes ZC_ALBANIA (LAG)
    (849, NULL, NULL), -- Aratoca (Santander): antes ZC_TOCA
    (850, N'ZC_BARBOSA (SAN)', NULL), -- Barbosa (Santander): antes ZC_BARBOSA (ANT)
    (854, NULL, NULL), -- Bolivar (Santander): antes ZC_CARMEN DE BOLIVAR
    (856, NULL, NULL), -- California (Santander): antes ZC_CALI
    (860, NULL, NULL), -- Cerrito (Santander): antes ZC_EL CERRITO
    (882, NULL, NULL), -- Guaca (Santander): antes ZC_GUACARI
    (883, NULL, NULL), -- Guadalupe (Santander): antes ZC_GUADALUPE (ANT)
    (887, N'ZC_HATO (SAN)', NULL), -- Hato (Santander): antes ZC_HATO COROZAL
    (892, NULL, NULL), -- La Paz (Santander): antes ZC_LA PAZ (CES)
    (903, NULL, NULL), -- Palmar (Santander): antes ZC_PALMAR DE VARELA
    (904, NULL, NULL), -- Palmas Del Socorro (Santander): antes ZC_SOCORRO
    (911, N'ZC_RIONEGRO (SAN)', NULL), -- Rionegro (Santander): antes ZC_RIONEGRO (ANT)
    (913, N'ZC_SAN ANDRES (SAN)', NULL), -- San Andres (Santander): antes ZC_SAN ANDRES TUMACO
    (917, NULL, NULL), -- San Jose De Miranda (Santander): antes ZC_SAN JOSE
    (918, NULL, NULL), -- San Miguel (Santander): antes ZC_SAN MIGUEL (PUT)
    (919, N'ZC_S VICENTE CHUCURI', NULL), -- San Vicente De Chucuri (Santander): antes sin código
    (920, NULL, NULL), -- Santa Barbara (Santander): antes ZC_S BARBARA (ANT)
    (928, NULL, NULL), -- Valle De San Jose (Santander): antes ZC_SAN JOSE
    (931, N'ZC_VILLANUEVA (SAN)', NULL), -- Villanueva (Santander): antes ZC_VILLANUEVA (CAS)
    (932, N'ZC_ZAPATOCA', NULL), -- Zapatoca (Santander): antes ZC_TOCA
    (943, NULL, NULL), -- La Union (Sucre): antes ZC_LA UNION (VAC)
    (944, NULL, NULL), -- Los Palmitos (Sucre): antes ZC_PALMITO
    (954, N'ZC_SAN PEDRO (SUC)', NULL), -- San Pedro (Sucre): antes ZC_SAN PEDRO (VAC)
    (970, N'ZC_COELLO', N'ZTC_ESPINAL_TOL'), -- Coello (Tolima): antes sin código
    (976, N'ZC_FLANDES', N'ZTC_ESPINAL_TOL'), -- Flandes (Tolima): antes ZC_ANDES
    (983, N'ZC_LIBANO', NULL), -- Libano (Tolima): antes ZC_MONTELIBANO
    (999, NULL, NULL), -- San Luis (Tolima): antes ZC_S LUIS PALENQUE
    (1011, NULL, NULL), -- Bolivar (Valle Del Cauca): antes ZC_CARMEN DE BOLIVAR
    (1014, N'ZC_BUGALAGRANDE', NULL), -- Bugalagrande (Valle Del Cauca): antes ZC_BUGA
    (1016, NULL, NULL), -- Calima (Valle Del Cauca): antes ZC_CALI
    (1024, N'ZC_FLORIDA (VAC)', N'ZTC_CALOTO'), -- Florida (Valle Del Cauca): antes ZC_LA FLORIDA
    (1033, N'ZC_PRADERA', N'ZTC_CALOTO'), -- Pradera (Valle Del Cauca): antes sin código
    (1034, NULL, NULL), -- Restrepo (Valle Del Cauca): antes ZC_RESTREPO (MET)
    (1039, N'ZC_TORO', NULL), -- Toro (Valle Del Cauca): antes sin código
    (1040, N'ZC_TRUJILLO', NULL), -- Trujillo (Valle Del Cauca): antes sin código
    (1054, NULL, NULL), -- Tame (Arauca): antes ZC_TAMESIS (ANT)
    (1058, N'ZC_HATO COROZAL', NULL), -- Hato Corozal (Casanare): antes ZC_COROZAL
    (1060, N'ZC_MANI', NULL), -- Mani (Casanare): antes ZC_CURUMANI
    (1069, N'ZC_S LUIS PALENQUE', NULL), -- San Luis De Palenque (Casanare): antes sin código
    (1084, NULL, NULL), -- Santiago (Putumayo): antes ZC_SANTIAGO DE TOLU
    (1087, NULL, NULL), -- San Andres (Archipielago De San Andres, Providencia Y): antes ZC_SAN ANDRES TUMACO
    (1093, NULL, NULL), -- La Victoria (Amazonas): antes ZC_LA VICTORIA (VAC)
    (1109, N'ZC_S J DEL GUAVIARE', NULL), -- San Jose Del Guaviare (Guaviare): antes ZC_SAN JOSE
    (1110, NULL, NULL), -- Calamar (Guaviare): antes ZC_CALAMAR (BOL)
    (1112, N'ZC_MIRAFLORES (GUV)', NULL)  -- Miraflores (Guaviare): antes ZC_MIRAFLORES (BOY);

-- Las comparaciones agregan '|' y usan una intercalación binaria: SQL Server ignora los espacios al final y las
-- mayúsculas al comparar, y algunas zonas venían guardadas con un espacio al final («ZTC_VILLAVICENCIO »).
-- Vista previa: cuántos cambian y cómo.
SELECT CASE WHEN m.NombreTarifasPlaza IS NOT NULL AND c.NombreTarifasPlaza IS NULL THEN N'Se le quita el código (era de otro municipio)'
            WHEN m.NombreTarifasPlaza IS NULL AND c.NombreTarifasPlaza IS NOT NULL THEN N'Gana su código'
            WHEN ISNULL(m.NombreTarifasPlaza, N'') <> ISNULL(c.NombreTarifasPlaza, N'') THEN N'Cambia de código'
            ELSE N'Solo cambia la zona (o se le quita un espacio al final)' END AS QuePasa,
       COUNT(*) AS Municipios
  FROM [dbo].[tbl_municipios] m
  JOIN @correccion c ON c.Id = m.Id
 WHERE ISNULL(m.NombreTarifasPlaza, N'') + N'|' COLLATE Latin1_General_BIN2 <> ISNULL(c.NombreTarifasPlaza, N'') + N'|' COLLATE Latin1_General_BIN2
    OR ISNULL(m.ZonaTarificacion, N'') + N'|' COLLATE Latin1_General_BIN2 <> ISNULL(c.ZonaTarificacion, N'') + N'|' COLLATE Latin1_General_BIN2
 GROUP BY CASE WHEN m.NombreTarifasPlaza IS NOT NULL AND c.NombreTarifasPlaza IS NULL THEN N'Se le quita el código (era de otro municipio)'
               WHEN m.NombreTarifasPlaza IS NULL AND c.NombreTarifasPlaza IS NOT NULL THEN N'Gana su código'
               WHEN ISNULL(m.NombreTarifasPlaza, N'') <> ISNULL(c.NombreTarifasPlaza, N'') THEN N'Cambia de código'
               ELSE N'Solo cambia la zona (o se le quita un espacio al final)' END;

BEGIN TRANSACTION;
UPDATE m
   SET m.NombreTarifasPlaza = c.NombreTarifasPlaza,
       m.ZonaTarificacion = c.ZonaTarificacion
  FROM [dbo].[tbl_municipios] m
  JOIN @correccion c ON c.Id = m.Id
 WHERE ISNULL(m.NombreTarifasPlaza, N'') + N'|' COLLATE Latin1_General_BIN2 <> ISNULL(c.NombreTarifasPlaza, N'') + N'|' COLLATE Latin1_General_BIN2
    OR ISNULL(m.ZonaTarificacion, N'') + N'|' COLLATE Latin1_General_BIN2 <> ISNULL(c.ZonaTarificacion, N'') + N'|' COLLATE Latin1_General_BIN2;
DECLARE @corregidos int = @@ROWCOUNT;
COMMIT TRANSACTION;
PRINT CONCAT(N'Parte B: ', @corregidos, N' municipios corregidos (0 si ya estaban bien).');

-- Comprobaciones
SELECT COUNT(*) AS MunicipiosConCodigo, COUNT(DISTINCT NombreTarifasPlaza) AS CodigosDistintos,
       SUM(CASE WHEN ZonaTarificacion IS NOT NULL THEN 1 ELSE 0 END) AS MunicipiosConZona
  FROM [dbo].[tbl_municipios] WHERE NombreTarifasPlaza IS NOT NULL;   -- esperado: 575, 575 y 127

SELECT Municipio, Departamento, NombreTarifasPlaza, ZonaTarificacion
  FROM [dbo].[tbl_municipios]
 WHERE Pais = N'CO' AND (
       (Municipio IN (N'IZA', N'SAN CALIXTO', N'CALIFORNIA', N'CHINACOTA', N'SOCOTA', N'PUEBLO BELLO', N'MANIZALES', N'BELLO',
                      N'COTA', N'CARTAGENA DE INDIAS', N'MINGUEO', N'NUEVA COLONIA'))
    OR (Municipio = N'ARMENIA') OR (Municipio = N'ZARAGOZA' AND Departamento = N'VALLE DEL CAUCA'))
 ORDER BY Municipio, Departamento;
GO
