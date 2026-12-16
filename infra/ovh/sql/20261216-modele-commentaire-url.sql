-- Modèle Commentaire : l'adresse du post Cézanne était écrite en dur
-- (https://lnkd.in/p/en-dDArq). On remet {url}. Le reste du texte est conservé.
-- N'écrit que si cette adresse est encore là. Un second passage ne change rien.
--
-- Contrôle avant :
--   SELECT MR_Id, MR_Type, MR_Contenu
--     FROM modeles_reseaux
--    WHERE MR_Id = 2 AND MR_Type = 'commentaire';
--
-- Retour arrière : 20261216-modele-commentaire-url-rollback.sql

UPDATE modeles_reseaux
   SET MR_Contenu = REPLACE(
         MR_Contenu,
         'https://lnkd.in/p/en-dDArq',
         '{url}'
       )
 WHERE MR_Id = 2
   AND MR_Type = 'commentaire'
   AND MR_Titre = 'Commentaire'
   AND MR_Contenu LIKE '%https://lnkd.in/p/en-dDArq%'
   AND MR_Contenu NOT LIKE '%{url}%';

-- Contrôle après :
--   SELECT MR_Id, MR_Contenu FROM modeles_reseaux WHERE MR_Id = 2;
--   -- attendu : {url} à la place de https://lnkd.in/p/en-dDArq
