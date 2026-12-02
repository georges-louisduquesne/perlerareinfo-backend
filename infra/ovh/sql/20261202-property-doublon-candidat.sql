-- File Admin des groupes à rapprocher (code postal + prix + surface à 1 m², 3 biens ou plus).
-- A executer UNIQUEMENT sur ordre ecrit explicite de l utilisateur.
-- Aucun impact sur les tables existantes. Retour arriere : 20261202-property-doublon-candidat-rollback.sql

-- Test a blanc (SELECT uniquement) :
-- SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'property_doublon_candidat';

CREATE TABLE IF NOT EXISTS property_doublon_candidat (
  PDC_GroupKey CHAR(64) NOT NULL,
  PDC_PropertyIds TEXT NOT NULL,
  PDC_PairCount INT NOT NULL,
  PDC_MemberCount INT NOT NULL,
  PDC_Cp VARCHAR(10) NOT NULL,
  PDC_Prix INT NOT NULL,
  PDC_SurfaceMin DOUBLE NOT NULL,
  PDC_SurfaceMax DOUBLE NOT NULL,
  PDC_Status VARCHAR(20) NOT NULL DEFAULT 'pending',
  PDC_BuiltAt DATETIME NOT NULL,
  PDC_ReviewedAt DATETIME NULL,
  PDC_ReviewedBy VARCHAR(100) NULL,
  PRIMARY KEY (PDC_GroupKey),
  INDEX idx_pdc_pending (PDC_Status, PDC_PairCount, PDC_GroupKey)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb3;

SELECT TABLE_NAME, TABLE_ROWS
FROM information_schema.TABLES
WHERE TABLE_SCHEMA = DATABASE()
  AND TABLE_NAME = 'property_doublon_candidat';
