-- Retour arrière : les 16 sollicitations du 16 décembre 2026, 9 h 46 à 9 h 50,
-- reviennent sur le post LinkedIn 7538898268207091712.

UPDATE sollicitations_reseaux AS s
  JOIN publications_reseaux AS p
    ON p.PUB_PostId = '7538898268207091712'
   AND p.PUB_Reseau = 'linkedin'
   SET s.SR_PostId = p.PUB_PostId,
       s.SR_Reseau = p.PUB_Reseau,
       s.SR_DatePublication = p.PUB_DatePublication
 WHERE s.SR_Id IN (75,76,77,78,79,80,81,82,83,84,85,86,87,88,89,90)
   AND s.SR_PostId = '4053322606165941791'
   AND s.SR_Reseau = 'instagram'
   AND s.SR_Type = 'like'
   AND s.SR_RefConseiller IN (239,3,0,140,367,282,164,356,322,231,274,357,178,290,339,117);
