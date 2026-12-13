using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    /// <summary>
    /// Runs only when BANNERLORD_PATH points at a game install that has the campaign DLL; otherwise
    /// the test is reported as skipped (xUnit 2.9.2 has no dynamic skip, so the attribute sets Skip).
    /// </summary>
    public sealed class GameDllFactAttribute : FactAttribute
    {
        public GameDllFactAttribute()
        {
            string dll = GameDriftTests.CampaignDllPath();
            if (dll == null)
                Skip = "BANNERLORD_PATH is not set or TaleWorlds.CampaignSystem.dll was not found.";
        }
    }

    /// <summary>
    /// Drift guard: after a game update that renames a quest field, the exclusion list no longer
    /// matches silently. This reads the game DLL's metadata (no game assembly is loaded) and fails
    /// when a listed type or field is gone, so a developer with the game installed notices.
    /// </summary>
    public class GameDriftTests
    {
        internal static string CampaignDllPath()
        {
            string root = Environment.GetEnvironmentVariable("BANNERLORD_PATH");
            if (string.IsNullOrWhiteSpace(root))
                return null;

            string dll = Path.Combine(root, "bin", "Win64_Shipping_Client", "TaleWorlds.CampaignSystem.dll");
            return File.Exists(dll) ? dll : null;
        }

        private sealed class Dll : IDisposable
        {
            private readonly PEReader _pe;
            public readonly MetadataReader Md;

            public Dll(string path)
            {
                _pe = new PEReader(File.OpenRead(path));
                Md = _pe.GetMetadataReader();
            }

            public void Dispose()
            {
                _pe.Dispose();
            }

            public List<TypeDefinition> TypesNamed(string name)
            {
                return Md.TypeDefinitions
                    .Select(h => Md.GetTypeDefinition(h))
                    .Where(t => Md.GetString(t.Name) == name)
                    .ToList();
            }

            /// <summary>Simple type name of a class-typed field, or null when the field is not a plain class.</summary>
            public string ClassFieldTypeName(FieldDefinition field)
            {
                BlobReader sig = Md.GetBlobReader(field.Signature);
                if (sig.ReadByte() != 0x06) // FIELD
                    return null;
                if (sig.ReadByte() != 0x12) // ELEMENT_TYPE_CLASS
                    return null;

                EntityHandle handle = sig.ReadTypeHandle();
                if (handle.Kind == HandleKind.TypeReference)
                    return Md.GetString(Md.GetTypeReference((TypeReferenceHandle)handle).Name);
                if (handle.Kind == HandleKind.TypeDefinition)
                    return Md.GetString(Md.GetTypeDefinition((TypeDefinitionHandle)handle).Name);
                return null;
            }
        }

        [GameDllFact]
        public void NotADemand_EntriesExistAsItemObjectFields()
        {
            using (var dll = new Dll(CampaignDllPath()))
            {
                foreach (QuestFieldRef entry in QuestDemands.NotADemand)
                {
                    List<TypeDefinition> types = dll.TypesNamed(entry.QuestType);
                    Assert.True(types.Count > 0, "quest type not found: " + entry.QuestType);

                    bool found = types.Any(t => t.GetFields()
                        .Select(h => dll.Md.GetFieldDefinition(h))
                        .Any(f => dll.Md.GetString(f.Name) == entry.Field
                                  && dll.ClassFieldTypeName(f) == "ItemObject"));
                    Assert.True(found, "no ItemObject field " + entry.QuestType + "." + entry.Field
                                       + " (renamed in a game update?)");
                }
            }
        }

        [GameDllFact]
        public void ImplicitQuestTypes_ExistInGameDll()
        {
            using (var dll = new Dll(CampaignDllPath()))
            {
                foreach (string type in QuestDemands.ImplicitQuestTypes)
                {
                    Assert.True(dll.TypesNamed(type).Count > 0, "quest type not found: " + type);
                }
            }
        }
    }
}
