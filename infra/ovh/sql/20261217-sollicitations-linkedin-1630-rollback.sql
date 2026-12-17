-- Remet les 9 likes LinkedIn sur le post Art nouveau du 11 décembre.
-- La copie sollicitations_reseaux_bak_20261217_li1630 est conservée.

UPDATE sollicitations_reseaux AS s
  JOIN sollicitations_reseaux_bak_20261217_li1630 AS b
    ON b.SR_Id = s.SR_Id
   SET s.SR_PostId = b.SR_PostId,
       s.SR_Reseau = b.SR_Reseau,
       s.SR_DatePublication = b.SR_DatePublication
 WHERE s.SR_Id IN (65,66,67,68,69,70,71,72,73);

-- Contrôle après :
--   SELECT COUNT(*) FROM sollicitations_reseaux
--    WHERE SR_Id IN (65,66,67,68,69,70,71,72,73)
--      AND SR_PostId = '7537105188386443264';
--   -- attendu : 9
