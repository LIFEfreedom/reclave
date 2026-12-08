using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static readonly HashSet<string> EffectClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Explosion", "Explosion_Spawn", "Ext_Model", "AttachModel", "PainBox", "FireWall",
        "StaffShockwave", "StaffShield", "Projectile", "Projectile_Tracer", "Tracer", "BurstArrow",
        "Arrow", "Bomb", "Bouncer", "Projectile_Bouncer", "Instant", "Projectile_Instant", "Homing",
        "Projectile_Homing", "HomingSkelAnim", "Projectile_HomingSkelAnim", "Weapon_Rocket",
        "Projectile_Rocketlauncher", "Emitter", "Siege",
    };

    private static readonly HashSet<string> WeaponClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "bow", "summon", "multiraysummon", "multispreadsummon", "releasesummon", "spheredamage",
        "stafffire", "staffsummon", "targetsummon", "thresholdsummon",
    };

    private static readonly HashSet<string> KnownMissingEffects = new(StringComparer.OrdinalIgnoreCase)
    {
        "explosion_bolt_magic", "attach_blood_vatar", "sparkles1",
    };

    private static readonly HashSet<string> KnownUnportedRpgClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "releasesummon", "targetsummon",
    };

    private static readonly HashSet<string> KnownDeadTemplates = new(StringComparer.OrdinalIgnoreCase)
    {
        "explosion_AAShell", "explosion_rocketuw", "explosion_bomb_vatar", "projectile_grappler",
        "explosion_fire1", "test_fire", "cm_bloodspurt", "cm_bloodspurt_long",
    };

    private static readonly HashSet<string> EffectReferenceKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "EXPLOSION", "EXPLOSIONUW", "TIMEOUT_EFFECT", "BOUNCE_EFFECT", "ATTACHCLASS",
        "ATTACHCLASSWORLD", "ATTACHCLASSCHAR", "DAMAGE_EFFECT", "TRAIL",
    };

    private static int EffectCheck(string sbz1)
    {
        var objectTemplates = TemplateLibrary.Load(sbz1);
        var rpgTemplates = TemplateLibrary.Load(sbz1, "rpgtemplates");
        var rpgFactory = new RpgFactory(rpgTemplates);
        var serverClasses = new ServerClassRegistry();
        GameServerClasses.Register(serverClasses);

        var classCounts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unresolved = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var knownMissing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var knownDead = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var checkedChains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var relevantTemplates = 0;

        foreach (var name in objectTemplates.Names)
        {
            var request = TemplateRequest(name);
            var chain = objectTemplates.Chain(request);
            var className = chain[^1];
            if (!EffectClasses.Contains(className))
            {
                continue;
            }

            relevantTemplates++;
            classCounts[className] = classCounts.GetValueOrDefault(className) + 1;
            if (!serverClasses.IsImplemented(className))
            {
                unresolved.Add($"template {name} -> class {className}");
            }

            foreach (var created in objectTemplates.Spawn(request))
            {
                foreach (var key in created.Keys.Children.Where(key => EffectReferenceKeys.Contains(key.Key)))
                {
                    CheckReference(name, key.Value);
                }
            }
        }

        var weaponCounts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in rpgTemplates.Names)
        {
            switch (rpgFactory.Create(name))
            {
                case RpgWeapon weapon when WeaponClasses.Contains(weapon.ClassName):
                    weaponCounts[weapon.ClassName] = weaponCounts.GetValueOrDefault(weapon.ClassName) + 1;
                    if (KnownUnportedRpgClasses.Contains(weapon.ClassName))
                    {
                        break;
                    }

                    CheckReference(name, weapon.Spawn);
                    CheckReference(name, weapon.DamageEffect);
                    CheckReference(name, weapon.EndSpawn);
                    CheckReference(name, weapon.Attack);
                    CheckReference(name, weapon.AttackEffect);
                    CheckReference(name, weapon.Shield);
                    CheckReference(name, weapon.Shockwave);
                    CheckReference(name, weapon.Summon);
                    break;
                case RpgAmmo ammo:
                    CheckReference(name, ammo.Spawn);
                    break;
            }
        }

        Console.WriteLine(Invariant($"effect templates: {relevantTemplates}; checked chains: {checkedChains.Count}; unresolved: {unresolved.Count}; known missing: {knownMissing.Count}; known dead: {knownDead.Count}"));
        Console.WriteLine("classes: " + string.Join(", ", classCounts.Select(pair => Invariant($"{pair.Key} {pair.Value}"))));
        Console.WriteLine("part-2 RPG classes: " + string.Join(", ", weaponCounts.Select(pair => Invariant($"{pair.Key} {pair.Value}"))));
        if (knownMissing.Count > 0)
        {
            Console.WriteLine("known missing: " + string.Join(", ", knownMissing));
        }

        if (knownDead.Count > 0)
        {
            Console.WriteLine("known dead: " + string.Join(", ", knownDead));
        }

        foreach (var failure in unresolved)
        {
            Console.WriteLine("FAIL " + failure);
        }

        return unresolved.Count == 0 ? 0 : 1;

        void CheckReference(string source, string? target)
        {
            target = TemplateReferenceName(target);
            if (target is null || !checkedChains.Add(target))
            {
                return;
            }

            if (KnownMissingEffects.Contains(target))
            {
                knownMissing.Add(target);
                return;
            }

            if (KnownDeadTemplates.Contains(target))
            {
                knownDead.Add(target);
                return;
            }

            if (objectTemplates.Find(target) is null)
            {
                if (!serverClasses.IsImplemented(target))
                {
                    unresolved.Add($"{source} -> missing {target}");
                }

                return;
            }

            var spawned = objectTemplates.Spawn(TemplateRequest(target));
            if (spawned.Count == 0)
            {
                unresolved.Add($"{source} -> {target} has no object class");
                return;
            }

            foreach (var created in spawned)
            {
                if (EffectClasses.Contains(created.ClassName) && !serverClasses.IsImplemented(created.ClassName)
                    || !serverClasses.Contains(created.ClassName))
                {
                    unresolved.Add($"{source} -> {target} -> class {created.ClassName}");
                }

                foreach (var key in created.Keys.Children.Where(key => EffectReferenceKeys.Contains(key.Key)))
                {
                    CheckReference(target, key.Value);
                }
            }
        }
    }

    /// <summary>An object of one key, CLASSNAME <paramref name="name"/>: what spawning a template by name evaluates.</summary>
    private static RegistryNode TemplateRequest(string name)
    {
        var request = new RegistryNode(name, "");
        request.SetValue("CLASSNAME", name);
        return request;
    }

    /// <summary>The template a reference key names: its value up to the first ',', trimmed; null when empty.</summary>
    private static string? TemplateReferenceName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var comma = value.IndexOf(',', StringComparison.Ordinal);
        var name = (comma >= 0 ? value[..comma] : value).Trim();
        return name.Length > 0 ? name : null;
    }
}
