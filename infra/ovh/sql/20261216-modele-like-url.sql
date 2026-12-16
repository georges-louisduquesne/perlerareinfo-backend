-- Modèle Like : l'adresse du post était écrite en dur.
-- Le WhatsApp partait avec ce lien, pendant que le tableau enregistrait
-- la publication choisie à l'écran. On remet {url}. Le reste du texte est conservé.
-- N'écrit que si l'adresse fixe du 16 décembre 2026 est encore là.
-- Un second passage ne change rien.
--
-- Contrôle avant :
--   SELECT MR_Id, MR_Type, MR_Contenu
--     FROM modeles_reseaux
--    WHERE MR_Id = 1 AND MR_Type = 'like';
--   -- attendu : le contenu contient
--   -- https://www.linkedin.com/posts/paris-artdevivre-patrimoine-ugcPost-7535717104516235265-ETkp/
--   -- et ne contient pas {url}
--
-- Retour arrière : 20261216-modele-like-url-rollback.sql
-- Le texte d'avant y est recopié. La table de sauvegarde n'a pas été créée :
-- le client SQL refuse le DDL sur perle-rareinfo. Ne pas la créer après coup,
-- elle copierait le modèle déjà corrigé.

UPDATE modeles_reseaux
   SET MR_Contenu = REPLACE(
         MR_Contenu,
         'https://www.linkedin.com/posts/paris-artdevivre-patrimoine-ugcPost-7535717104516235265-ETkp/',
         '{url}'
       )
 WHERE MR_Id = 1
   AND MR_Type = 'like'
   AND MR_Titre = 'Like'
   AND MR_Contenu LIKE '%https://www.linkedin.com/posts/paris-artdevivre-patrimoine-ugcPost-7535717104516235265-ETkp/%'
   AND MR_Contenu NOT LIKE '%{url}%';

-- Contrôle après :
--   SELECT MR_Id, MR_Contenu
--     FROM modeles_reseaux
--    WHERE MR_Id = 1 AND MR_Type = 'like';
--   -- attendu : {url} à la place de l'adresse LinkedIn, une seule fois
