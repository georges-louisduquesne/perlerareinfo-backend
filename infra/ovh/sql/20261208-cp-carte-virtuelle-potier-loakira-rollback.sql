-- Retour arrière : Charlotte Potier (382) redevient une chaîne vide,
-- Delphine Loakira (408) redevient NULL. Valeurs lues le 8 décembre 2026.

UPDATE conseillers_personnels
   SET CP_CarteVirtuelle = ''
 WHERE CP_RefConseiller = 382
   AND CP_Prenom = 'Charlotte'
   AND CP_NomFamille = 'Potier'
   AND CP_CarteVirtuelle = 'https://perle-rare.com/fr/carte-virtuelle-charlotte-potier/';

UPDATE conseillers_personnels
   SET CP_CarteVirtuelle = NULL
 WHERE CP_RefConseiller = 408
   AND CP_Prenom = 'Delphine'
   AND CP_NomFamille = 'Loakira'
   AND CP_CarteVirtuelle = 'https://perle-rare.com/fr/carte-virtuelle-delphine-loakira/';
