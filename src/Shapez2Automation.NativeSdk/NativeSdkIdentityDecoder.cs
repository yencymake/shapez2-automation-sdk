using System;

namespace Shapez2Automation.NativeSdk;

// Preload through the owning SDK factory before constructing this warm lookup.
// This is deliberately separate from any feature's serialized-item codec.
internal sealed class NativeSdkIdentityDecoder
{
    private readonly IShapeRegistry registry;
    private readonly IShapeIdManager ids;
    internal NativeSdkIdentityDecoder(IShapeRegistry registry,IShapeIdManager ids)
    { this.registry=registry;this.ids=ids; }
    internal ShapeItem Decode(string hash)
    {
        var id=ids.Resolve(hash);
        if(!id.IsValid) throw new InvalidOperationException("cost-shape-unresolved");
        var item=registry.GetItem(id);
        if(item.Definition.Hash!=hash) throw new InvalidOperationException("cost-shape-identity-mismatch");
        return item;
    }
}
