using Resonite.Code.Layout;
using Resonite.Code.Syntax;

namespace Resonite.Objects.Saving;

/// <summary>A value a node member holds beyond its wires.</summary>
public abstract record NodeValue;

/// <summary>A constant, encoded as Type: ValueInput&lt;float&gt;.Value = 2.</summary>
public sealed record LiteralNodeValue(Expression Value, string Type) : NodeValue;

/// <summary>A reference member pointing at an element of the object: a slot, a component or one of its members.</summary>
public sealed record ElementNodeValue(ReferenceExpression Reference) : NodeValue;

/// <summary>A global port (SyncRef&lt;IGlobalValueProxy&lt;T&gt;&gt;: UpdatingUser, ElementSource.Source). The engine reads it
/// through a GlobalReference&lt;Type&gt; component on the node's own slot whose Reference is the element, so that
/// component is written beside the node and the port points at it.</summary>
public sealed record GlobalNodeValue(ReferenceExpression Reference, string Type) : NodeValue;

/// <summary>What a node holds that its wires do not say: member values, and for a drive node the field it drives.</summary>
public sealed record NodeContent(IReadOnlyDictionary<string, NodeValue> Members, ReferenceExpression? DriveTarget = null)
{
    public static NodeContent Empty { get; } = new(new Dictionary<string, NodeValue>());
}

/// <summary>A graph of the object, lowered to nodes and laid out by Resonite.Code. Content reads each node's
/// payload; it is the one seam that follows the shape Resonite.Code gives FluxNode.Payload.</summary>
public sealed record LaidOutGraph(LayoutResult Layout, Func<FluxNode, NodeContent> Content);
