-- Cartes virtuelles de Charlotte Potier (382) et Delphine Loakira (408).
-- Avant : 382 a une chaîne vide, 408 est NULL. Aucune des deux n'a de lien.
-- N'écrit que tant que le champ est vide. Un second passage ne change rien.
-- Les URL sont en ASCII. La table est en latin1.
--
-- Contrôle avant :
--   SELECT CP_RefConseiller, CP_Prenom, CP_NomFamille, CP_CarteVirtuelle
--     FROM conseillers_personnels
--    WHERE CP_RefConseiller IN (382, 408);
--
-- Retour arrière : 20261208-cp-carte-virtuelle-potier-loakira-rollback.sql

CREATE TABLE IF NOT EXISTS conseillers_personnels_bak_20261208_carte_potier_loakira
  AS SELECT CP_RefConseiller, CP_Prenom, CP_NomFamille, CP_CarteVirtuelle
       FROM conseillers_personnels
      WHERE CP_RefConseiller IN (382, 408);

UPDATE conseillers_personnels
   SET CP_CarteVirtuelle = 'https://perle-rare.com/fr/carte-virtuelle-charlotte-potier/'
 WHERE CP_RefConseiller = 382
   AND CP_Prenom = 'Charlotte'
   AND CP_NomFamille = 'Potier'
   AND CP_Mel = 'charlotte.potier@perle-rare.com'
   AND (CP_CarteVirtuelle IS NULL OR CP_CarteVirtuelle = '');

UPDATE conseillers_personnels
   SET CP_CarteVirtuelle = 'https://perle-rare.com/fr/carte-virtuelle-delphine-loakira/'
 WHERE CP_RefConseiller = 408
   AND CP_Prenom = 'Delphine'
   AND CP_NomFamille = 'Loakira'
   AND CP_Mel = 'delphine.loakira@perle-rare.com'
   AND (CP_CarteVirtuelle IS NULL OR CP_CarteVirtuelle = '');

-- Contrôle après :
--   SELECT CP_RefConseiller, CP_CarteVirtuelle
--     FROM conseillers_personnels
--    WHERE CP_RefConseiller IN (382, 408);
