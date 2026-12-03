-- Retire les index des rôles négociateur et second apporteur de Biens/NonVus.
-- Aucune donnée à restaurer.
ALTER TABLE contacts_recherche DROP INDEX IX_contacts_recherche_negociateur2;
ALTER TABLE contacts_recherche DROP INDEX IX_contacts_recherche_negociateur;
ALTER TABLE contacts_recherche DROP INDEX IX_contacts_recherche_apporteur2;
