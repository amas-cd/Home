// Home pour Windows — reprendre la sauvegarde d'un jeu faite avec Ryujinx. Beaucoup de joueurs ont déjà une partie avancée dans cet
// émulateur : au premier lancement d'un jeu Switch, Home regarde s'il en existe une sur le PC et propose de la reprendre.
// Home ne lit que le dossier de Ryujinx de l'utilisateur, ne le modifie jamais, et ne copie rien sans qu'on ait dit oui.
using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace Home;

public static class SauvegardeRyujinx
{
    /// Le dossier de Ryujinx (et de ses variantes, qui gardent le même) : %APPDATA%\Ryujinx. HOME_RYUJINX le remplace, pour les essais.
    static string Racine => Environment.GetEnvironmentVariable("HOME_RYUJINX") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ryujinx");

    /// La sauvegarde de ce jeu (numéro de titre, 16 chiffres hexadécimaux) : son dossier et la date de son dernier fichier.
    /// Ryujinx range chaque sauvegarde sous un numéro à lui (bis/user/save/<numéro>/0) ; son index (imkvdb.arc) dit quel numéro va
    /// avec quel jeu : une suite d'entrées « IMEN », taille de la clé, taille de la valeur, la clé (qui commence par le numéro de
    /// titre) puis la valeur (qui commence par le numéro de la sauvegarde). S'il y en a plusieurs (plusieurs profils), la plus récente.
    public static (string dossier, DateTime date)? Trouver(string titre) => Chercher(titre) is { } s ? (s.dossier, s.date) : null;
    /// Les émulateurs de la famille de yuzu (Eden, Suyu, Citron, Sudachi…) rangent autrement : nand/user/save/0000000000000000/<joueur>/<titre>.
    static readonly string[] famille = ["yuzu", "eden", "suyu", "citron", "sudachi", "torzu"];
    /// La sauvegarde la plus récente de ce jeu, tous émulateurs confondus, avec le nom de celui d'où elle vient
    public static (string dossier, DateTime date, string source)? Chercher(string titre)
    {
        (string, DateTime, string)? meilleure = TrouverRyujinx(titre) is { } r ? (r.dossier, r.date, "Ryujinx") : null;
        try
        {
            var appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (var nom in famille)
            {
                var racine = Path.Combine(appdata, nom, "nand", "user", "save", "0000000000000000"); if (!Directory.Exists(racine)) continue;
                foreach (var joueur in Directory.GetDirectories(racine))
                    foreach (var d in Directory.GetDirectories(joueur).Where(x => Path.GetFileName(x).Equals(titre, StringComparison.OrdinalIgnoreCase)))
                    {
                        var fichiers = Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).ToList(); if (fichiers.Count == 0) continue;
                        var date = fichiers.Max(File.GetLastWriteTime);
                        if (meilleure == null || date > meilleure.Value.Item2) meilleure = (d, date, char.ToUpper(nom[0]) + nom[1..]);
                    }
            }
        }
        catch (Exception e) { Journal.Ecrire("sauvegarde d'émulateur : " + e.Message); }
        Journal.Ecrire(meilleure is { } m ? $"sauvegarde de {titre} trouvée dans {m.Item3}, du {m.Item2:dd/MM/yyyy}" : $"sauvegarde de {titre} : rien trouvé (Ryujinx {(Directory.Exists(Racine) ? "installé" : "absent")}, index {(File.Exists(Path.Combine(Racine, "bis", "system", "save", "8000000000000000", "0", "imkvdb.arc")) ? "présent" : "absent")})");
        return meilleure;
    }
    static (string dossier, DateTime date)? TrouverRyujinx(string titre)
    {
        try
        {
            var index = Path.Combine(Racine, "bis", "system", "save", "8000000000000000", "0", "imkvdb.arc");
            if (!File.Exists(index) || !ulong.TryParse(titre, System.Globalization.NumberStyles.HexNumber, null, out var id)) return null;
            var d = File.ReadAllBytes(index); (string, DateTime)? meilleure = null;
            for (var i = 0; i + 12 <= d.Length; i++)
            {
                if (d[i] != 'I' || d[i + 1] != 'M' || d[i + 2] != 'E' || d[i + 3] != 'N') continue;
                int cle = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(i + 4)), valeur = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(i + 8));
                if (cle < 8 || valeur < 8 || cle > 0x200 || valeur > 0x200 || i + 12 + cle + valeur > d.Length) continue;
                if (BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(i + 12)) != id) continue;
                var numero = BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(i + 12 + cle));
                var dossier = Path.Combine(Racine, "bis", "user", "save", numero.ToString("x16"), "0");
                if (!Directory.Exists(dossier)) continue;
                var fichiers = Directory.EnumerateFiles(dossier, "*", SearchOption.AllDirectories).ToList(); if (fichiers.Count == 0) continue;   // une partie jamais enregistrée
                var date = fichiers.Max(File.GetLastWriteTime);
                if (meilleure == null || date > meilleure.Value.Item2) meilleure = (dossier, date);
            }
            return meilleure;
        }
        catch (Exception e) { Journal.Ecrire("sauvegarde Ryujinx : " + e.Message); return null; }
    }

    /// Où ScarletNX range la sauvegarde de ce jeu : save/user.<uid>/<numéro de titre> dans son dossier de données. L'uid est celui du
    /// joueur de ScarletNX (users/users.ini), ou celui du dossier de sauvegardes déjà là. null : il n'existe pas encore (le jeu n'a
    /// jamais tourné), on ne peut pas savoir où poser la sauvegarde.
    static string? Cible(string titre)
    {
        try
        {
            var sauvegardes = Path.Combine(Moteur.Donnees, "save");
            var la = Directory.Exists(sauvegardes) ? Directory.GetDirectories(sauvegardes, "user.*") : [];
            // le dossier de ce jeu s'il existe déjà (quel que soit le joueur), sinon celui du premier joueur
            foreach (var u in la) if (Directory.GetDirectories(u).FirstOrDefault(x => Path.GetFileName(x).Equals(titre, StringComparison.OrdinalIgnoreCase)) is { } existant) return existant;
            string? uid = null; var ini = Path.Combine(Moteur.Donnees, "users", "users.ini");
            if (File.Exists(ini) && Regex.Match(File.ReadAllText(ini), @"^\s*uid\s*=\s*([0-9a-fA-F]{32})\s*$", RegexOptions.Multiline) is { Success: true } m) uid = m.Groups[1].Value;
            if (uid != null) return Path.Combine(sauvegardes, "user." + uid, titre);
            if (la.Length == 1) return Path.Combine(la[0], titre);
            // Aucun joueur encore (le jeu n'a jamais tourné) : Home crée le premier, comme ScarletNX le ferait à sa mise en route
            // (users/users.ini, un uid de la forme d'un UUID v4). Sans ça la sauvegarde n'était proposée qu'après une première partie,
            // donc jamais si le jeu ne démarrait pas (vu sur un vrai PC).
            if (la.Length == 0 && !File.Exists(ini))
            {
                uid = Guid.NewGuid().ToString("N");
                Directory.CreateDirectory(Path.GetDirectoryName(ini)!); File.WriteAllText(ini, $"[user1]\nuid={uid}\nnickname=Player\n");
                Journal.Ecrire("joueur ScarletNX créé pour reprendre une sauvegarde");
                return Path.Combine(sauvegardes, "user." + uid, titre);
            }
            return null;
        }
        catch { return null; }
    }
    static bool AUnePartie(string cible) { try { var d = Path.Combine(cible, "0"); return Directory.Exists(d) && Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any(); } catch { return false; } }

    /// Copie la sauvegarde de Ryujinx dans celle de ScarletNX (ses fichiers vont dans « 0 », le dernier enregistrement). Une partie
    /// ScarletNX déjà là est mise de côté dans sauvegardes/, jamais écrasée.
    static string? Reprendre(string titre, string source)
    {
        try
        {
            if (Cible(titre) is not { } cible) return "ScarletNX n'a pas encore de joueur : lance le jeu une fois, puis reprends la sauvegarde dans Options";
            if (AUnePartie(cible))
            {
                var cote = Dossiers.Fichier("sauvegardes", titre + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.CreateDirectory(Path.GetDirectoryName(cote)!); Directory.Move(cible, cote);
                Journal.Ecrire($"sauvegarde ScarletNX de {titre} mise de côté");
            }
            var zero = Path.Combine(cible, "0"); Directory.CreateDirectory(zero);
            foreach (var f in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var vers = Path.Combine(zero, Path.GetRelativePath(source, f)); Directory.CreateDirectory(Path.GetDirectoryName(vers)!); File.Copy(f, vers, true);
            }
            Journal.Ecrire($"sauvegarde Ryujinx reprise pour {titre}");
            return null;
        }
        catch (Exception e) { Journal.Ecrire("reprise de la sauvegarde Ryujinx : " + e.Message); return "La sauvegarde n'a pas pu être copiée : " + Construction.SansChemin(e.Message); }
    }

    static string Titre(Jeu j) => Path.GetFileName(j.Dossier.TrimEnd('\\', '/'));
    /// Au premier lancement d'un jeu Switch : une sauvegarde Ryujinx existe-t-elle, et sait-on où la poser ? Si oui la question est
    /// posée (une seule fois par jeu) et `ensuite` lance le jeu ; false : rien à demander, le jeu se lance tout de suite.
    public static bool Proposer(Bibliotheque lib, Jeu j, Action ensuite)
    {
        if (j.Origine != Origine.Switch || lib.Config.SauvegardesDemandees.Contains(j.Id)) return false;
        var titre = Titre(j);
        if (Chercher(titre) is not { } s)
        {   // rien trouvé : on le dit une fois, avec de quoi montrer le dossier soi-même, puis le jeu se lance
            lib.Config.SauvegardesDemandees.Add(j.Id); lib.Enregistrer();
            Aucune(lib, j, ensuite, premier: true);
            return true;
        }
        if (Cible(titre) == null) return false;
        Menu(lib, j, s, ensuite, premier: true);
        return true;
    }
    /// Y a-t-il une sauvegarde Ryujinx pour ce jeu ? (pour le choix « Sauvegarde Ryujinx » des options)
    public static bool Existe(Jeu j) => j.Origine == Origine.Switch;
    /// Depuis les options : la sauvegarde trouvée, sinon le dossier à montrer soi-même (Ryujinx portable, autre disque, autre émulateur)
    public static void Ouvrir(Bibliotheque lib, Jeu j)
    {
        if (Chercher(Titre(j)) is { } s) { Menu(lib, j, s, lib.OuvrirOptions, premier: false); return; }
        Aucune(lib, j, lib.OuvrirOptions, premier: false);
    }
    /// Aucune sauvegarde trouvée : au premier lancement (une seule fois) et dans les options. On peut montrer le dossier soi-même
    /// (Ryujinx portable, autre disque, autre émulateur), ou continuer sans.
    static void Aucune(Bibliotheque lib, Jeu j, Action ensuite, bool premier)
    {
        var m = new Menu
        {
            Titre = premier ? "Tu as déjà une partie ?" : "Reprendre une sauvegarde", SousTitre = j.Nom, Symbole = "arrow.down.circle", Retour = premier ? null : lib.OuvrirOptions,
            Alerte = "Home n'a trouvé aucune sauvegarde de ce jeu sur ce PC",
            Texte = "Il a regardé dans Ryujinx et dans les émulateurs de la famille de yuzu, à leur place habituelle. Si tu as une partie ailleurs (Ryujinx portable, autre disque), montre son dossier : celui qui contient les fichiers de la partie."
                + (premier ? " Tu pourras aussi le faire plus tard dans Options." : ""),
        };
        if (premier) m.Elements.Add(new("Commencer une nouvelle partie", "play.fill", () => { lib.FermerMenus(); ensuite(); }) { Teinte = Icones.Vert });
        m.Elements.Add(new("Choisir le dossier de la sauvegarde", "folder", async () =>
        {
            if (lib.ChoisirDossier == null || await lib.ChoisirDossier("Le dossier de la sauvegarde du jeu") is not { } d) return;
            if (!Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any()) { lib.Dire("Ce dossier est vide"); return; }
            var zero = Path.Combine(d, "0");   // un dossier de Ryujinx : la partie est dans « 0 »
            var erreur = Reprendre(Titre(j), Directory.Exists(zero) && !Directory.Exists(Path.Combine(d, "slot_00")) ? zero : d);
            lib.FermerMenus(); lib.Dire(erreur ?? "Sauvegarde reprise : ta partie continue ici");
            if (premier && erreur == null) ensuite();
        }, "Home copie son contenu, sans y toucher"));
        if (!premier) m.Elements.Add(new("Annuler", "xmark", lib.OuvrirOptions) { Teinte = Icones.Gris });
        lib.Ouvrir(m);
    }
    static void Menu(Bibliotheque lib, Jeu j, (string dossier, DateTime date, string source) s, Action ensuite, bool premier)
    {
        var titre = Titre(j); var deja = Cible(titre) is { } c && AUnePartie(c);
        void Noter() { if (!lib.Config.SauvegardesDemandees.Contains(j.Id)) { lib.Config.SauvegardesDemandees.Add(j.Id); lib.Enregistrer(); } }
        var m = new Menu
        {
            Titre = "Reprendre ta sauvegarde ?", SousTitre = j.Nom, Symbole = "arrow.down.circle", Retour = premier ? null : lib.OuvrirOptions,
            Alerte = $"Une sauvegarde {s.source} du {s.date:d MMMM yyyy} est sur ce PC",
            Texte = $"Home peut la copier pour que tu continues ta partie ici. Celle de {s.source} n'est pas touchée." + (deja ? " La partie déjà commencée dans Home est mise de côté, pas effacée." : ""),
        };
        m.Elements.Add(new("Oui, reprendre ma partie", "checkmark", () =>
        {
            Noter(); var erreur = Reprendre(titre, s.dossier);
            lib.FermerMenus(); lib.Dire(erreur ?? "Sauvegarde reprise : ta partie continue ici");
            if (premier) ensuite();
        }, "Copie la sauvegarde de " + s.source) { Teinte = Icones.Vert });
        m.Elements.Add(new(premier ? "Non, nouvelle partie" : "Non", "xmark", () => { Noter(); lib.FermerMenus(); ensuite(); }, premier ? "Tu pourras la reprendre plus tard dans Options" : null) { Teinte = Icones.Gris });
        lib.Ouvrir(m);
    }
}
