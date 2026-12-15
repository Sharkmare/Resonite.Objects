using Resonite.Code.Catalogs;
using Resonite.Objects.Saving;

namespace Resonite.Objects.Tests;

/// <summary>One object with a member of every kind beyond fields and references.</summary>
public static class MemberFixtures
{
    public static string Catalog => Path.Combine(RepositoryPaths.Root, "fixtures", "catalog", "members-catalog.json");

    public static Catalog LoadedCatalog { get; } = Code.Catalogs.Catalog.Load(Catalog);

    public const string ObjectName = "Members";
    public const string ChildName = "Head";
    public const int CallbackValue = 7;

    // RandomObjectSpawner.OnAttach sets SpawnSpace, which a loaded component does not run.
    public const string Text = """
        object Members as members {
          TypeField as valueType { Type = typeof(float3) }
          TypeField as componentType { Type = typeof(ValueField<int>) }
          TypeField as noType { Type = null }
          TypeList as types { Types = [typeof(int), typeof(Slot), typeof(float3)] }
          ValueArray<float3> as points { Values = [float3(1, 2, 3), float3(4, 5, 6)] }
          AlphaOverLifetimeLinearGradient as fade { AlphaOverLifetime = [key(0, 1), key(0.5, 0.25), key(1, 0)] }
          BezierTubeMesh as tube {
            Points = [key(0, float3(0, 0, 0), float3(0, 0, -1), float3(0, 0, 1)), key(1, float3(0, 1, 0), float3(0, 0, -1), float3(0, 0, 1))]
          }
          ValueDictionary<BodyNode, float> as weights { Values = { Hips: 1.5, Spine: 2 } }
          ValueDictionary<string, int> as counts { Values = { "one": 1, "two": 2 } }
          ValueDictionary<int, string> as names { Values = { 3: "three", 10: "ten" } }
          ReferenceDictionary<BodyNode, Slot> as bones { References = { Head: @head, Hips: @members } }
          AvatarObjectPermissions as permissions { Tags = { Mode = Blacklist; List = ["held", "worn"] } }
          ColorListInitializer as colours {
            Colors = [{ Color = colorX(1, 0, 0, 1, sRGB); Weight = 2 }, { Weight = 0.5 }]
          }
          CallbackValueArgument<int> as callback { Value = 7 }
          ButtonActionTrigger as trigger { OnPressed = @callback.Call; OnReleased = null }
          RandomObjectSpawner as spawner { SpawnSpace = { LocalSpace = @members; UseParentSpace = true } }
          CharacterEventTrigger as character { TriggerEntered = [@spawner.SpawnAtPoint, @spawner.SpawnAtPoint] }
          StripeMesh as stripe { Points = [StripePoint(float3(0, 0, 0), floatQ(0, 0, 0, 1), 0.1), StripePoint(float3(0, 1, 0), floatQ(0, 0.5, 0, 0.75), 0.05)] }
          TubeMesh as tubePoints { Points = [TubePoint(float3(0, 0, 0), 0.1), TubePoint(float3(0, 1, 0), 0.02)] }
          slot Head as head { }
        }
        """;

    public static SaveOutcome Save(string? text = null) =>
        ObjectSaver.Build(text ?? Text, LoadedCatalog, SaveTestSupport.Profile, ObjectName);
}
