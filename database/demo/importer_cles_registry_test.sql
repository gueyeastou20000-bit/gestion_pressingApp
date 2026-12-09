-- Import local des clés générées par PressingLicenceRegistry vers PressingManager.
-- Le fichier ne contient que les empreintes SHA-256; aucun code de clé en clair.
-- À exécuter après la migration 024_activation_cles_abonnement.sql sur la base pressing.
BEGIN;
INSERT INTO public.licence_cle_activation (empreinte_cle, type_licence, duree_jours, expire_le, statut) VALUES (decode('54b22cc7cd725cb657aebbdfc7a39b7dde94aac8d3785c718888ebb93774b8d7','hex'), 'MAX', 365, '2027-01-08 03:53:14+00'::timestamptz, 'DISPONIBLE') ON CONFLICT (empreinte_cle) DO NOTHING;
INSERT INTO public.licence_cle_activation (empreinte_cle, type_licence, duree_jours, expire_le, statut) VALUES (decode('ff5de7fd8de56e99ef9f51cfe19776cf6cfc35ef0d54cac9bf074bfbdc81ed40','hex'), 'PREMIUM', 365, '2027-01-08 03:53:44+00'::timestamptz, 'DISPONIBLE') ON CONFLICT (empreinte_cle) DO NOTHING;
INSERT INTO public.licence_cle_activation (empreinte_cle, type_licence, duree_jours, expire_le, statut) VALUES (decode('20b4221a33003477ae77b9f86337eaade34aa44690d2a886905f1a0f555ed827','hex'), 'PREMIUM', 365, '2027-01-08 03:53:44+00'::timestamptz, 'DISPONIBLE') ON CONFLICT (empreinte_cle) DO NOTHING;
COMMIT;
