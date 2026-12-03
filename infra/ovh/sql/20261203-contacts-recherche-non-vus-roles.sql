-- GET Biens/NonVus : trois des six branches (C_2emeApporteur, C_Negociateur,
-- C_2emeNegociateur) ne sont pas en tête de l'index Groupe. MariaDB parcourt
-- alors property_contact (~567k lignes) pour chacune.
-- C_Apporteur est déjà couvert par Groupe. C_NomFamilleConseiller et
-- C_2emeConseiller ont déjà IX_contacts_recherche_conseiller et
-- IX_contacts_recherche_conseiller2 (20261118-biens-non-vus-index.sql).
-- Aucune ligne modifiée. Retour arrière : le script rollback.

-- Contrôle avant (doit renvoyer 0 ligne) :
-- SELECT INDEX_NAME, COLUMN_NAME
-- FROM information_schema.STATISTICS
-- WHERE TABLE_SCHEMA = 'perle-rareinfo'
--   AND TABLE_NAME = 'contacts_recherche'
--   AND INDEX_NAME IN (
--     'IX_contacts_recherche_apporteur2',
--     'IX_contacts_recherche_negociateur',
--     'IX_contacts_recherche_negociateur2'
--   );

ALTER TABLE contacts_recherche
  ADD INDEX IX_contacts_recherche_apporteur2 (C_2emeApporteur),
  ALGORITHM=INPLACE, LOCK=NONE;

ALTER TABLE contacts_recherche
  ADD INDEX IX_contacts_recherche_negociateur (C_Negociateur),
  ALGORITHM=INPLACE, LOCK=NONE;

ALTER TABLE contacts_recherche
  ADD INDEX IX_contacts_recherche_negociateur2 (C_2emeNegociateur),
  ALGORITHM=INPLACE, LOCK=NONE;

-- Contrôle après : type=ref, key=IX_contacts_recherche_negociateur, pas de ALL
-- sur property_contact.
-- EXPLAIN SELECT cr.C_RefContact
-- FROM contacts_recherche cr
-- INNER JOIN property_contact pc
--   ON pc.PC_RefContact = cr.C_RefContact AND pc.PC_Actif = 1 AND pc.PC_Vu = 0
-- INNER JOIN property p ON p.P_PropertyId = pc.PC_PropertyId AND p.P_DateFin IS NULL
-- WHERE cr.C_Statut = 'CLIENT ACTIF'
--   AND cr.C_TypeRecherche = '0'
--   AND cr.C_Negociateur = 'probe';
