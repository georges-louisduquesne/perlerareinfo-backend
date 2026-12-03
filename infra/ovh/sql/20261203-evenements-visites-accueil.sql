-- Accueil « dernières visites » (Evenements/ClientsLast).
-- Chaque chargement lit les ~30k RV VISITE SEUL / RV VISITE CLIENT
-- (index E_TypeEvenement seul, puis filesort sur E_Date) et les recompte.
-- Cet index permet, pour un type donné, de prendre les 10 dates les plus
-- récentes sans parcourir l'historique.
-- Aucune ligne n'est modifiée. Pas de table de sauvegarde.
--
-- Contrôle avant (0 ligne attendue) :
--   SHOW INDEX FROM evenements WHERE Key_name = 'IX_evenements_type_statut_date';
--
-- Retour arrière : 20261203-evenements-visites-accueil-rollback.sql

ALTER TABLE evenements
  ADD INDEX IX_evenements_type_statut_date (E_TypeEvenement, E_Statut, E_Date),
  ALGORITHM=INPLACE, LOCK=NONE;

-- Contrôle après :
--   SHOW INDEX FROM evenements WHERE Key_name = 'IX_evenements_type_statut_date';
--   -- 3 lignes : E_TypeEvenement, E_Statut, E_Date
