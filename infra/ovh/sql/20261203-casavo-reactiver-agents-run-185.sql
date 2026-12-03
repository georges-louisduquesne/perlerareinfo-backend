-- Annule la désactivation Casavo du 1er décembre 2026 (actor_search 185,
-- casavo-agents-scraper). Le scrape a marqué 18 agents « Absent du listing Casavo
-- (01/12/2026) » alors que leurs fiches sont en ligne (statut ACTIVATED).
-- Sonia Lukic (15669) : https://casavo.com/fr/nos-agents/900/sonia-lukic/
-- et la page https://casavo.com/fr/nos-agents/?zone=Paris
--
-- Avant : C_Statut = 'Inactif' et C_Com = 'Absent du listing Casavo (01/12/2026)'.
-- Ces 18 fiches n'avaient pas d'autre commentaire.
-- Les 3 autres contacts Casavo déjà inactifs avant ce run ne sont pas dans la liste.
--
-- À blanc le 3 décembre 2026 : 18 contacts encore Inactif avec ce commentaire.
-- Appliqué le 3 décembre 2026 : 18 contacts repassés Actif, commentaire d'absence retiré.

UPDATE contact_intermediaire
SET C_Statut = 'Actif',
    C_Com = ''
WHERE C_Statut = 'Inactif'
  AND C_Com = 'Absent du listing Casavo (01/12/2026)'
  AND C_RefIntermediaire = 5879
  AND C_RefCtcInter IN (
    15651, 15653, 15654, 15656, 15658, 15659, 15660, 15662, 15663,
    15665, 15666, 15667, 15669, 15671, 15672, 15673, 15674, 15676
  );

-- Retour arrière :
-- UPDATE contact_intermediaire
-- SET C_Statut = 'Inactif',
--     C_Com = 'Absent du listing Casavo (01/12/2026)'
-- WHERE C_Statut = 'Actif'
--   AND C_Com = ''
--   AND C_RefIntermediaire = 5879
--   AND C_RefCtcInter IN (
--     15651, 15653, 15654, 15656, 15658, 15659, 15660, 15662, 15663,
--     15665, 15666, 15667, 15669, 15671, 15672, 15673, 15674, 15676
--   );
