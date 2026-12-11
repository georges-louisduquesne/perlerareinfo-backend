-- Dedoublonne separement les biens actifs et les biens expires sis au
-- 31 Rue de Seine, 75006 Paris, au prix de 2 500 000 EUR.
-- Ordre ecrit du 2026-12-10.
--
-- Separation stricte Actifs / Expires :
--   - Groupe actif (3 biens, P_State = 1, P_DateFin IS NULL) :
--       maitre : 69c27340-6d92-11f1-8214-973205af7c99 (deja maitre de b8d59590-e793-11f1-a68f-5937003e0fc8)
--       a rattacher (1 bien) : 101dce00-cbf9-11f1-972c-6f5ad7008ef5
--   - Groupe expire (23 biens, P_State = 0, P_DateFin IS NOT NULL) :
--       maitre : 3b7cf180-b571-11ee-a417-c521438f13f7 (plus ancien par P_DateDebut)
--       a rattacher (22 biens) : les 22 autres fiches expirees au 31 Rue de Seine 75006 a 2 500 000 EUR
-- Aucun lien entre le groupe expire et le groupe actif (evite que DoublonPublicationEnd ferme les actifs).
--
-- Retour arriere : 20261210-doublons-31-rue-de-seine-75006-rollback.sql

-- 1. Test a blanc (SELECT uniquement) : doit afficher 1 actif a lier et 22 expires a lier.
SELECT
  SUM(CASE WHEN P_State = 1 AND (P_DateFin IS NULL OR P_DateFin < '1000-01-01')
                AND P_PropertyId = '101dce00-cbf9-11f1-972c-6f5ad7008ef5'
                AND (P_DoublonPropertyId IS NULL OR P_DoublonPropertyId = '') THEN 1 ELSE 0 END) AS actifs_a_lier,
  SUM(CASE WHEN P_State = 0 AND P_DateFin IS NOT NULL AND P_DateFin >= '1000-01-01'
                AND P_PropertyId <> '3b7cf180-b571-11ee-a417-c521438f13f7'
                AND (P_DoublonPropertyId IS NULL OR P_DoublonPropertyId = '') THEN 1 ELSE 0 END) AS expires_a_lier
FROM property
WHERE P_CP = '75006'
  AND P_AdresseNum = '31'
  AND P_AdresseRue = 'Rue de Seine'
  AND P_Prix = 2500000;

-- 2. Table de sauvegarde avant modification (ne pas supprimer).
CREATE TABLE IF NOT EXISTS property_doublon_bak_20261210_seine31 (
  P_PropertyId VARCHAR(40) NOT NULL PRIMARY KEY,
  P_State INT UNSIGNED NOT NULL,
  P_DoublonPropertyId_Before VARCHAR(40) NULL,
  BackedUpAt DATETIME NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb3;

START TRANSACTION;

INSERT IGNORE INTO property_doublon_bak_20261210_seine31
  (P_PropertyId, P_State, P_DoublonPropertyId_Before, BackedUpAt)
SELECT P_PropertyId, P_State, P_DoublonPropertyId, NOW()
FROM property
WHERE P_PropertyId IN (
  '101dce00-cbf9-11f1-972c-6f5ad7008ef5',
  '61f1f4a0-3884-11ef-829e-c9f3ad9cd6ea',
  '266e1d00-f917-11f0-879f-d93103285a37',
  'cedeaaa0-fb50-11f0-8a64-ad69c8a38d0b',
  '09c71d20-fb68-11f0-b915-81f171ac1638',
  'a9f3dd10-fe9c-11f0-8fa3-39d301e59447',
  '67abe900-fee9-11f0-aad7-8766e783f027',
  'e0cda7c0-032a-11f1-8dc8-75558c6cfc56',
  '5dd372b0-0333-11f1-8dc8-75558c6cfc56',
  '50e2e480-0cef-11f1-94c5-03f01c4ae8d3',
  '743082b0-123c-11f1-ac56-754314b62c87',
  '06826ba0-1491-11f1-b08e-5723bcefb14f',
  '09b27dc0-15c1-11f1-ac52-e37a642648db',
  'e5d25b50-2281-11f1-abcb-ab476906d4ae',
  '98162f10-34bd-11f1-9fee-2b393293d953',
  'b23cc610-4098-11f1-9914-91421073ee47',
  '85f9e9e0-413b-11f1-9914-91421073ee47',
  '0c317610-8c26-11f1-9b8f-9335aefe33fd',
  'f9f21040-9247-11f1-841e-6b2bea0f5b05',
  '1ce7d950-9396-11f1-841e-6b2bea0f5b05',
  '709d1400-9fdc-11f1-af40-89d768ed8fd2',
  'f90d6620-a31d-11f1-a0fc-e3ef4395c75a',
  '73223860-ca46-11f1-b587-21992d485e72'
);

-- 3a. Groupe actif : rattache 101dce00 au maitre actif 69c27340.
UPDATE property
SET P_DoublonPropertyId = '69c27340-6d92-11f1-8214-973205af7c99'
WHERE P_PropertyId = '101dce00-cbf9-11f1-972c-6f5ad7008ef5'
  AND P_State = 1
  AND (P_DateFin IS NULL OR P_DateFin < '1000-01-01')
  AND (P_DoublonPropertyId IS NULL OR P_DoublonPropertyId = '');

-- Trace de confirmation sur le groupe actif (protege le lien lors des passages Yanport).
INSERT INTO property_doublon_review
  (PDR_PropertyIdA, PDR_PropertyIdB, PDR_Decision, PDR_Reason, PDR_ReviewedBy, PDR_ReviewedAt)
VALUES
  ('101dce00-cbf9-11f1-972c-6f5ad7008ef5', '69c27340-6d92-11f1-8214-973205af7c99', 'confirmed', 'manuel-31-rue-de-seine', 'admin', NOW()),
  ('101dce00-cbf9-11f1-972c-6f5ad7008ef5', 'b8d59590-e793-11f1-a68f-5937003e0fc8', 'confirmed', 'manuel-31-rue-de-seine', 'admin', NOW()),
  ('69c27340-6d92-11f1-8214-973205af7c99', 'b8d59590-e793-11f1-a68f-5937003e0fc8', 'confirmed', 'manuel-31-rue-de-seine', 'admin', NOW())
ON DUPLICATE KEY UPDATE
  PDR_Decision = VALUES(PDR_Decision),
  PDR_Reason = VALUES(PDR_Reason),
  PDR_ReviewedBy = VALUES(PDR_ReviewedBy),
  PDR_ReviewedAt = VALUES(PDR_ReviewedAt);

-- 3b. Groupe expire : rattache les 22 autres fiches expirees au maitre expire 3b7cf180.
UPDATE property
SET P_DoublonPropertyId = '3b7cf180-b571-11ee-a417-c521438f13f7'
WHERE P_State = 0
  AND P_DateFin IS NOT NULL AND P_DateFin >= '1000-01-01'
  AND (P_DoublonPropertyId IS NULL OR P_DoublonPropertyId = '')
  AND P_PropertyId IN (
    '61f1f4a0-3884-11ef-829e-c9f3ad9cd6ea',
    '266e1d00-f917-11f0-879f-d93103285a37',
    'cedeaaa0-fb50-11f0-8a64-ad69c8a38d0b',
    '09c71d20-fb68-11f0-b915-81f171ac1638',
    'a9f3dd10-fe9c-11f0-8fa3-39d301e59447',
    '67abe900-fee9-11f0-aad7-8766e783f027',
    'e0cda7c0-032a-11f1-8dc8-75558c6cfc56',
    '5dd372b0-0333-11f1-8dc8-75558c6cfc56',
    '50e2e480-0cef-11f1-94c5-03f01c4ae8d3',
    '743082b0-123c-11f1-ac56-754314b62c87',
    '06826ba0-1491-11f1-b08e-5723bcefb14f',
    '09b27dc0-15c1-11f1-ac52-e37a642648db',
    'e5d25b50-2281-11f1-abcb-ab476906d4ae',
    '98162f10-34bd-11f1-9fee-2b393293d953',
    'b23cc610-4098-11f1-9914-91421073ee47',
    '85f9e9e0-413b-11f1-9914-91421073ee47',
    '0c317610-8c26-11f1-9b8f-9335aefe33fd',
    'f9f21040-9247-11f1-841e-6b2bea0f5b05',
    '1ce7d950-9396-11f1-841e-6b2bea0f5b05',
    '709d1400-9fdc-11f1-af40-89d768ed8fd2',
    'f90d6620-a31d-11f1-a0fc-e3ef4395c75a',
    '73223860-ca46-11f1-b587-21992d485e72'
  );

COMMIT;

-- 4. Controle apres : 1 groupe actif (3 biens) et 1 groupe expire (23 biens).
SELECT
  P_State,
  COALESCE(NULLIF(P_DoublonPropertyId, ''), P_PropertyId) AS groupe,
  COUNT(*) AS nb_biens
FROM property
WHERE P_CP = '75006'
  AND P_AdresseNum = '31'
  AND P_AdresseRue = 'Rue de Seine'
  AND P_Prix = 2500000
GROUP BY P_State, groupe;
