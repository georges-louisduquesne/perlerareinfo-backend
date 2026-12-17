-- Rattache les 9 likes LinkedIn du 16 décembre 2026, 10 h 38 à 10 h 40,
-- au post publié à 10 h 30 (7538898268207091712, patrimoine architectural).
-- Ils étaient sur le post Art nouveau du 11 décembre (7537105188386443264),
-- encore affiché parce que LinkedIn n'avait pas été rechargé.
-- Le solde de quota n'est pas touché : une sollicitation a bien eu lieu.
--
-- Contrôle avant :
--   SELECT COUNT(*) FROM sollicitations_reseaux
--    WHERE SR_Id IN (65,66,67,68,69,70,71,72,73)
--      AND SR_Reseau = 'linkedin'
--      AND SR_PostId = '7537105188386443264'
--      AND SR_Type = 'like';
--   -- attendu : 9
--   SELECT SR_Id FROM sollicitations_reseaux
--    WHERE SR_Reseau = 'linkedin'
--      AND SR_PostId = '7538898268207091712'
--      AND SR_RefConseiller IN (0,3,343,374,102,256,128,193,305);
--   -- attendu : aucune ligne
--
-- Retour arrière : 20261217-sollicitations-linkedin-1630-rollback.sql

CREATE TABLE IF NOT EXISTS sollicitations_reseaux_bak_20261217_li1630
  AS SELECT * FROM sollicitations_reseaux
      WHERE SR_Id IN (65,66,67,68,69,70,71,72,73);

-- La date est copiée depuis la publication. Un littéral datetime est décalé
-- d'une heure par le client SQL : ne pas l'écrire à la main.
UPDATE sollicitations_reseaux AS s
  JOIN publications_reseaux AS p
    ON p.PUB_PostId = '7538898268207091712'
   AND p.PUB_Reseau = 'linkedin'
   SET s.SR_PostId = p.PUB_PostId,
       s.SR_DatePublication = p.PUB_DatePublication
 WHERE s.SR_Id IN (65,66,67,68,69,70,71,72,73)
   AND s.SR_PostId = '7537105188386443264'
   AND s.SR_Reseau = 'linkedin'
   AND s.SR_Type = 'like'
   AND s.SR_RefConseiller IN (0,3,343,374,102,256,128,193,305);

-- Contrôle après :
--   SELECT COUNT(*) FROM sollicitations_reseaux
--    WHERE SR_Id IN (65,66,67,68,69,70,71,72,73)
--      AND SR_PostId = '7538898268207091712'
--      AND DATE_FORMAT(SR_DatePublication, '%Y-%m-%d %H:%i:%s') = '2026-12-16 10:30:13';
--   -- attendu : 9
