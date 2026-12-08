using Microsoft.Xna.Framework;
using Reclave.Formats.Models;
using Reclave.Rendering;
using System.Text.Json;
using Num = System.Numerics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class GuiModelViewTests
{
    [Fact]
    public void RigidMatricesAndViewportFitMatchOriginalX86()
    {
        using var stream = typeof(GuiModelViewTests).Assembly.GetManifestResourceStream("GuiModelView.json")!;
        using var data = JsonDocument.Parse(stream);
        foreach (var row in Fixture.Rows(data.RootElement, "Rotations"))
        {
            var kind = row.GetProperty("ItemType").GetString()!;
            var time = row.GetProperty("Time").GetSingle();
            var world = GuiModelView.Create(new(-1,-1,-1), new(1,1,1), 500, 375, time, kind).World;
            float[] actual = [world.M11,world.M12,world.M13,world.M14, world.M21,world.M22,world.M23,world.M24,
                world.M31,world.M32,world.M33,world.M34, world.M41,world.M42,world.M43,world.M44];
            var bits = Fixture.Rows(row, "MatrixBits").Select(value => value.GetUInt32()).ToArray();
            for (var i = 0; i < actual.Length; i++)
            {
                var expected = BitConverter.UInt32BitsToSingle(bits[i]);
                Assert.True(actual[i] == expected, $"{kind}/{time}, element{i}: original {expected:R}, actual {actual[i]:R}");
            }
        }
        foreach (var row in Fixture.Rows(data.RootElement, "Viewports"))
        {
            var width = row.GetProperty("Width").GetInt32(); var height = row.GetProperty("Height").GetInt32();
            var scale = BitConverter.UInt32BitsToSingle(row.GetProperty("ScaleBits").GetUInt32());
            var view = GuiModelView.Create(new(-10,-20,-30), new(10,20,30), width, height, 0);
            Assert.Equal(scale * .5f, view.Projection.M11);
            Assert.Equal((float)(scale * (double)width / height * .5), view.Projection.M22);
            Assert.InRange(MathF.Abs(view.Eye.X - scale * 60 * .33f), 0, .00002f);
        }
        foreach (var row in Fixture.Rows(data.RootElement, "Centering"))
        {
            var min = Fixture.Rows(row, "Min").Select(v => v.GetSingle()).ToArray();
            var max = Fixture.Rows(row, "Max").Select(v => v.GetSingle()).ToArray();
            var view = GuiModelView.Create(new(min[0],min[1],min[2]), new(max[0],max[1],max[2]), 500,375,2.5f,"MELEE",animated:true);
            var expected = Fixture.Rows(row, "Translation").Select(v => v.GetSingle()).ToArray();
            Assert.Equal(new Vector3(expected[0],expected[1],expected[2]),view.World.Translation);
        }
    }

    [Theory]
    [InlineData(500, 375)]
    [InlineData(250, 500)]
    [InlineData(700, 210)]
    public void PerspectiveUsesOriginalFov20MinimumAspectAndBoxFit(int width, int height)
    {
        var view = GuiModelView.Create(new(-10,-20,-30), new(10,20,30), width, height, 0);
        var aspect = (double)width / height;
        var xScale = 1 / Math.Tan(10 * Math.PI / 180) * Math.Min(1, (4.0/3) / aspect);
        Assert.InRange(view.Projection.M11, (float)xScale - .00001f, (float)xScale + .00001f);
        Assert.InRange(view.Projection.M22, (float)(xScale * aspect) - .00001f, (float)(xScale * aspect) + .00001f);
        Assert.InRange(view.Eye.X, (float)(2*xScale*60*.33) - .0001f, (float)(2*xScale*60*.33) + .0001f);
        Assert.Equal(0, view.Eye.Y); Assert.Equal(0, view.Eye.Z);
        var center = Vector3.Transform(Vector3.Zero, view.View);
        Assert.InRange(center.X, -.00001f, .00001f); Assert.InRange(center.Y, -.00001f, .00001f);
        Assert.True(center.Z < -4);
    }

    [Fact]
    public void RigidRotationKeepsCenterAndUsesOriginalCategoryTilts()
    {
        var min = new Num.Vector3(20,30,40); var max = new Num.Vector3(40,50,60);
        var center = new Vector3(30,40,50);
        foreach (var kind in new[] { "", "MELEE", "RANGED", "SHIELD" })
        {
            var view = GuiModelView.Create(min, max, 500, 375, 2.5f, kind);
            Assert.InRange(Vector3.Transform(center, view.World).Length(), 0, .00001f);
        }
        var quarter = GuiModelView.Create(min, max, 500, 375, 2.5f);
        AssertNear(new Vector3(0,-1,0), Vector3.TransformNormal(Vector3.UnitX, quarter.World));
        var ranged = GuiModelView.Create(min, max, 500, 375, 0, "RANGED");
        AssertNear(new Vector3(.9510565f,0,-.309017f), Vector3.TransformNormal(Vector3.UnitX, ranged.World));
        var melee = GuiModelView.Create(min, max, 500, 375, 0, "MELEE");
        AssertNear(new Vector3(.9510565f,0,.309017f), Vector3.TransformNormal(Vector3.UnitX, melee.World));
        AssertNear(new Vector3(.01940334f,.9980267f,-.05971733f), Vector3.TransformNormal(Vector3.UnitY, melee.World));
    }

    [Fact]
    public void AnimatedPathCentersPoseBoxWithoutRigidSpin()
    {
        var view = GuiModelView.Create(new(10,20,30), new(30,40,70), 500, 375, 2.5f, "MELEE", animated:true);
        Assert.Equal(Matrix.CreateTranslation(-20,-30,-50), view.World);
        Assert.NotEqual(Matrix.Identity, view.View); Assert.NotEqual(Matrix.Identity, view.Projection);
    }

    [Fact]
    public void PoseBoundsCancelRootAndFollowFirstChildAsOriginalGetBox()
    {
        var mesh = new XmdMesh([], [], new(-1,-2,-3), new(1,2,3));
        var root = Num.Matrix4x4.CreateTranslation(80,70,60);
        var child = Num.Matrix4x4.CreateRotationZ(MathF.PI/2) * root;
        var bounds = GuiModelView.PoseBounds(mesh, [root,child]);
        Assert.InRange(Num.Vector3.Distance(new(-2,-1,-3), bounds.Min), 0, .00001f);
        Assert.InRange(Num.Vector3.Distance(new(2,1,3), bounds.Max), 0, .00001f);
        Assert.Equal((mesh.BoundsMin, mesh.BoundsMax), GuiModelView.PoseBounds(mesh, [root]));
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.InRange(Vector3.Distance(expected,actual), 0, .00001f);
}
