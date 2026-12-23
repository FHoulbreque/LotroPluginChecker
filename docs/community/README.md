# Communauté — posts LOTRO Interface et Discord

## Fichiers

- `lotrointerface-post-bbcode.txt` : message complet en anglais, français et allemand, à coller dans l’éditeur BBCode de phpBB.
- `discord-post.md` : **corps seul** du post de présentation en anglais, prêt à coller dans un forum Discord (3 934 caractères, limite Discord 4 000), avec le lien GitHub et les captures anglaises.
- Accueil dans trois langues, versions réduites pour le forum (800×511) : `forum-overview-en-800.png`, `forum-overview-fr-800.png`, `forum-overview-de-800.png`.
- Autres onglets en anglais, versions réduites (800×511) : `forum-catalogue-en-800.png`, `forum-github-en-800.png`, `forum-my-plugins-en-800.png`, `forum-backups-en-800.png`, `forum-settings-en-800.png`.
- Les captures originales 1366×873 sont disponibles dans le même dossier sans le suffixe `-800`.

## Mise en ligne

1. Vérifier que `docs/community/lotrointerface-post-bbcode.txt` est bien sur la branche `main` du dépôt (les images sont chargées depuis `raw.githubusercontent.com`).
2. Coller le contenu du fichier dans l’éditeur BBCode du forum.
3. Aucun placeholder à remplacer : le texte renvoie au bouton de téléchargement de la page LOTRO Interface et cite GitHub pour le code source et les versions portables.
4. Les images sont déjà intégrées par liens GitHub externes : aucune pièce jointe inline n’est nécessaire. Elles sont volontairement servies en 800 px de large pour ne pas déborder du forum.
5. Prévisualiser les trois sections et vérifier que les captures et les liens GitHub/Licence s’affichent.
6. Publier.

## Notes

- Les consignes SmartScreen sont dans les trois langues : l’avertissement est normal car la release candidate n’est pas signée ; cliquer sur « Informations complémentaires » / « More info » puis « Exécuter quand même » / « Run anyway ».
- La version actuelle est `1.0.0-rc.6` et la licence est MIT. Les posts décrivent les ZIP locaux, les collections `.lpcpack` et les sources GitHub/logicielles.
- Le post inclut explicitement, en anglais, français et allemand, que le projet a été
  développé avec l’aide de l’intelligence artificielle.
- Le dépôt est `https://github.com/FHoulbreque/LotroPluginChecker`.

## Post Discord

1. Titre suggéré du post de forum Discord : **LOTRO Plugin Checker — open-source Windows companion for LOTRO plugins**
2. Copier **tout le contenu** de `discord-post.md` dans le corps du post Discord. Ce fichier ne contient que le message (pas de titre, pas de notes, pas de markdown de documentation), donc l’ensemble peut être collé tel quel. Longueur mesurée : **3 934 caractères** (3 980 avec fins de ligne CRLF), sous la limite Discord de 4 000.
3. Le texte est en anglais et pointe vers le dépôt GitHub. Il utilise les URL brutes des six captures anglaises en 800 px, qui s’intègrent automatiquement dans Discord.
4. Si l’intégration automatique des images ne fonctionne pas dans le salon, joindre directement les fichiers `-800.png` listés dans `docs/screenshots/` et retirer les lignes d’URL correspondantes.
5. Le post ne contient pas de numéro de version : il reste valable pour les prochaines mises à jour.
