-- Retour arrière : le modèle Like reprend l'adresse LinkedIn écrite en dur,
-- lue le 16 décembre 2026 avant le remplacement par {url}.

UPDATE modeles_reseaux
   SET MR_Contenu = REPLACE(
         MR_Contenu,
         '{url}',
         'https://www.linkedin.com/posts/paris-artdevivre-patrimoine-ugcPost-7535717104516235265-ETkp/'
       )
 WHERE MR_Id = 1
   AND MR_Type = 'like'
   AND MR_Titre = 'Like'
   AND MR_Contenu = CONCAT(
         'Bonjour {prenom},', CHAR(10),
         'Pourrais-tu stp liker ces deux publications Perle Rare ?', CHAR(10),
         '{url}', CHAR(10),
         'Merci et à bientôt !', CHAR(10),
         'Marion'
       );
