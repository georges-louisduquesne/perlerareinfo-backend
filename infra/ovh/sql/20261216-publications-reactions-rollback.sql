-- Retour arrière pour 20261216-publications-reactions.sql.
--
-- Contrôle avant :
--   SELECT COLUMN_NAME FROM information_schema.COLUMNS
--    WHERE TABLE_SCHEMA = 'perle-rareinfo'
--      AND TABLE_NAME = 'publications_reseaux'
--      AND COLUMN_NAME = 'PUB_Reactions';
--   -- attendu : une ligne
--
-- La table publications_reseaux_bak_20261216_reactions est conservée.

ALTER TABLE publications_reseaux
  DROP COLUMN PUB_Reactions;
