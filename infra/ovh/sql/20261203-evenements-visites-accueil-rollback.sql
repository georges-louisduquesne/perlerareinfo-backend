-- Retire l'index d'accueil « dernières visites ».
-- Aucune ligne de evenements n'est modifiée.

ALTER TABLE evenements
  DROP INDEX IX_evenements_type_statut_date;
