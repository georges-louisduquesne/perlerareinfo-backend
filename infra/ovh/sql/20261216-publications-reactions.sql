-- Heure du like constaté et commentaires Instagram (compte + heure de Paris).
-- La page reste lisible tant que cette colonne n'existe pas : seuls les comptes
-- déjà stockés dans PUB_Likeurs peuvent alors être reconnus, sans délai.
--
-- Contrôle avant :
--   SELECT COLUMN_NAME FROM information_schema.COLUMNS
--    WHERE TABLE_SCHEMA = 'perle-rareinfo'
--      AND TABLE_NAME = 'publications_reseaux'
--      AND COLUMN_NAME = 'PUB_Reactions';
--   -- attendu : aucune ligne
--
-- Retour arrière : 20261216-publications-reactions-rollback.sql

CREATE TABLE IF NOT EXISTS publications_reseaux_bak_20261216_reactions
  AS SELECT * FROM publications_reseaux;

ALTER TABLE publications_reseaux
  ADD COLUMN PUB_Reactions TEXT NULL,
  ALGORITHM=INPLACE, LOCK=NONE;
