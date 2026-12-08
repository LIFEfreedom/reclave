using System.Reflection;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV2 I11: каждое имя каталога <see cref="PrivateMembers"/> обязано существовать
/// в продукте — переименование приватного члена ломает ровно этот тест.</summary>
public static class PrivateMembersTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

    [Fact]
    public static void PrivateMemberNamesResolve()
    {
        var missing = new List<string>();
        foreach (var (type, names) in PrivateMembers.All)
        {
            foreach (var name in names)
            {
                if (type.GetField(name, Private) is null && type.GetMethod(name, Private) is null
                    && type.GetProperty(name, Private | BindingFlags.Public) is null)
                { missing.Add($"{type.Name}.{name}"); }
            }
        }
        Assert.Empty(missing);
    }
}
