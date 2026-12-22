# GlassDock

Le Dock du Mac, version Windows : une barre d'applis en verre dépoli, qui se cache toute seule.

![GlassDock](images/glassdock.png)

- Apparaît quand la souris touche le bord de l'écran, en haut ou en bas
- Effet loupe au survol, point sur les applis ouvertes
- Glisser-déposer pour ajouter, déplacer ou retirer
- Taille, teinte, opacité et arrondi réglables en direct

![Teintes](images/glassdock-couleurs.png)

> Les captures sont des mises en scène avec des applis Windows courantes.

## Compiler

Rien à installer, le compilateur C# fourni par Windows suffit :

```powershell
.\build.ps1
```

Au premier lancement, GlassDock s'inscrit au démarrage de Windows (réglable dans ses paramètres). Les réglages sont dans `%APPDATA%\GlassDock`.

## Licence

[MIT](LICENSE)

---

Construit par Thierry « T-tøø » en dialoguant avec [Claude Code](https://claude.com/claude-code). D'autres projets sur [mon portfolio](https://titou06fr.github.io/portfolio/).
