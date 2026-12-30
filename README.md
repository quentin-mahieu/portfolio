# Portfolio de Camille Laurent

Site de portfolio personnel realise avec HTML, CSS et JavaScript dans le cadre du cours
"Introduction au developpement web" (parcours Microsoft Full Stack Developer sur Coursera).

## Apercu

- **HTML** : structure semantique (en-tetes, sections, listes, formulaire, boite de dialogue native).
- **CSS** : variables, Flexbox, CSS Grid, transitions, thème clair et thème sombre,
  et mise en page adaptative (media queries) pour ordinateur, tablette et mobile.
- **JavaScript** : bascule de thème memorisee, menu mobile, filtres de projets,
  fenetre de detail, validation du formulaire, animations d'apparition et retour en haut.
- **Accessibilite** : lien d'evitement, textes alternatifs, attributs ARIA, navigation au clavier,
  focus visible et respect de `prefers-reduced-motion`.

## Structure

```text
index.html        Page unique du portfolio
styles.css        Feuille de style
script.js         Interactions JavaScript
images/           Illustrations SVG (avatar, banniere, vignettes des projets, favicon)
```

## Site en ligne

GitHub Pages : https://quentin-mahieu.github.io/portfolio/

## Lancer le site en local

Ouvrir `index.html` dans un navigateur, ou lancer un serveur statique depuis ce dossier :

```bash
python3 -m http.server 8000
```

Puis ouvrir http://localhost:8000.
