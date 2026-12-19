// SPDX-License-Identifier: MIT

namespace fennecs.demos.tinyffr.Engine;

/// <summary>
///     TinyFFR refuses to dispose a resource that another one still uses (a texture inside a material,
///     a light inside a scene), so resources must go in reverse order of creation. This keeps that order.
/// </summary>
public sealed class ResourceStack : IDisposable
{
    private readonly List<IDisposable> _resources = [];

    public T Track<T>(T resource) where T : IDisposable
    {
        _resources.Add(resource);
        return resource;
    }

    public void Dispose()
    {
        for (var i = _resources.Count - 1; i >= 0; i--) _resources[i].Dispose();
        _resources.Clear();
    }
}
