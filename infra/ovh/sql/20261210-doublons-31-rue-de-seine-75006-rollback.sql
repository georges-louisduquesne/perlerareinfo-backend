-- Retour arriere de 20261210-doublons-31-rue-de-seine-75006.sql.
-- Avant execution, les 23 fiches ci-dessous avaient toutes P_DoublonPropertyId IS NULL
-- (verifie par le SELECT de controle prealable).
-- Ce script remet P_DoublonPropertyId = NULL sur ces 23 fiches exactes
-- (en laissant intact le lien preexistant de b8d59590-e793-11f1-a68f-5937003e0fc8 -> 69c27340)
-- et retire les 3 confirmations ajoutees dans property_doublon_review.

START TRANSACTION;

UPDATE property
SET P_DoublonPropertyId = NULL
WHERE P_PropertyId = '101dce00-cbf9-11f1-972c-6f5ad7008ef5'
  AND P_DoublonPropertyId = '69c27340-6d92-11f1-8214-973205af7c99';

UPDATE property
SET P_DoublonPropertyId = NULL
WHERE P_DoublonPropertyId = '3b7cf180-b571-11ee-a417-c521438f13f7'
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

DELETE FROM property_doublon_review
WHERE PDR_Reason = 'manuel-31-rue-de-seine';

COMMIT;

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
