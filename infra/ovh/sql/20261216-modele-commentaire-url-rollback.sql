-- Retour arrière : le modèle Commentaire reprend l'adresse Cézanne écrite en dur,
-- lue le 16 décembre 2026 avant le remplacement par {url}.

UPDATE modeles_reseaux
   SET MR_Contenu = REPLACE(
         MR_Contenu,
         '{url}',
         'https://lnkd.in/p/en-dDArq'
       )
 WHERE MR_Id = 2
   AND MR_Type = 'commentaire'
   AND MR_Titre = 'Commentaire'
   AND MR_Contenu = CONCAT(
         'Bonjour {prenom},', CHAR(10),
         'Pourrais-tu stp copier-coller un message en commentaire de cette publication ?', CHAR(10),
         '{url}', CHAR(10),
         'Voici le message que je te suggère :', CHAR(10),
         'Une belle illustration de tout ce qui rend Paris si inspirante au quotidien.', CHAR(10),
         'Merci et à bientôt !'
       );
