-- Rattrapage du 16 décembre 2026, 9 h 46 à 9 h 50.
-- Marion a envoyé le lien Instagram https://www.instagram.com/p/DhAS29UlN4f/
-- (post 4053322606165941791, publié à 9 h 35).
-- Les 16 lignes ont été enregistrées sur le post LinkedIn jumeau
-- 7538898268207091712, publié à 9 h 30, parce que le modèle Like
-- contenait une adresse fixe et non {url}.
-- Le solde de quota n'est pas touché : une sollicitation a bien eu lieu.
-- Clémence Kamienny (280), déjà enregistrée sur Instagram à 9 h 40, n'est pas dans ce lot.
-- Les 9 likes LinkedIn Art nouveau de 9 h 38 à 9 h 40 ne sont pas déplacés :
-- c'est un autre post, et le message reçu n'est pas connu.
--
-- Contrôle avant :
--   SELECT COUNT(*) FROM sollicitations_reseaux
--    WHERE SR_Id BETWEEN 75 AND 90
--      AND SR_PostId = '7538898268207091712'
--      AND SR_Reseau = 'linkedin';
--   -- attendu : 16
--   SELECT SR_RefConseiller FROM sollicitations_reseaux
--    WHERE SR_Reseau = 'instagram'
--      AND SR_PostId = '4053322606165941791'
--      AND SR_RefConseiller IN (239,3,0,140,367,282,164,356,322,231,274,357,178,290,339,117);
--   -- attendu : aucune ligne
--
-- Retour arrière : 20261216-sollicitations-jacquemart-instagram-rollback.sql

-- La date est copiée depuis la publication. Un littéral datetime est décalé
-- d'une heure par le client SQL : ne pas l'écrire à la main.
UPDATE sollicitations_reseaux AS s
  JOIN publications_reseaux AS p
    ON p.PUB_PostId = '4053322606165941791'
   AND p.PUB_Reseau = 'instagram'
   SET s.SR_PostId = p.PUB_PostId,
       s.SR_Reseau = p.PUB_Reseau,
       s.SR_DatePublication = p.PUB_DatePublication
 WHERE s.SR_Id IN (75,76,77,78,79,80,81,82,83,84,85,86,87,88,89,90)
   AND s.SR_PostId = '7538898268207091712'
   AND s.SR_Reseau = 'linkedin'
   AND s.SR_Type = 'like'
   AND s.SR_RefConseiller IN (239,3,0,140,367,282,164,356,322,231,274,357,178,290,339,117);

-- Contrôle après :
--   SELECT SR_Reseau, COUNT(*) FROM sollicitations_reseaux
--    WHERE SR_PostId IN ('4053322606165941791','7538898268207091712')
--    GROUP BY SR_Reseau;
--   -- attendu : instagram 17 (16 + Clémence), linkedin 0
