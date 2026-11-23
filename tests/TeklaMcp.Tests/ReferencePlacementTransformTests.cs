using TeklaMcp.Core.Ifc;
using TeklaMcp.Core.Models;
using Xunit;

namespace TeklaMcp.Tests;

/// <summary>Reference-model insertion transforms (issue #44: Rotation3D vs scalar Rotation).</summary>
public class ReferencePlacementTransformTests
{
    [Fact]
    public void Applies_rotation3d_when_scalar_rotation_is_zero_and_warns()
    {
        // Field case from #44: Tekla 2026 UI rotated overlay -90° about Z -> Rotation=0,
        // Rotation3D has AxisX=(0,-1,0), AxisY=(1,0,0), AxisZ=(0,0,1).
        var tx = ReferencePlacementTransform.Create(
            position: new Point3D(1000, 2000, 500),
            scale: 1.0,
            rotationDegrees: 0.0,
            rotation3DAxisX: new Point3D(0, -1, 0),
            rotation3DAxisY: new Point3D(1, 0, 0),
            rotation3DAxisZ: new Point3D(0, 0, 1));

        Assert.Equal("rotation3d", tx.Source);
        Assert.NotNull(tx.Warning);
        Assert.Contains("Rotation3D", tx.Warning);

        // Local (9000, 0, 100) rotated -90° about Z -> (0, -9000, 100) + Position(1000, 2000, 500)
        var worldOrigin = tx.TransformPoint(new Point3D(9000, 0, 100));
        Assert.Equal(1000, worldOrigin.X);
        Assert.Equal(-7000, worldOrigin.Y);
        Assert.Equal(600, worldOrigin.Z);

        // Local X (1,0,0) -> (0,-1,0); Local Y (0,1,0) -> (1,0,0); Local Z (0,0,1) -> (0,0,1)
        var wx = tx.TransformDirection(new Point3D(1, 0, 0));
        var wy = tx.TransformDirection(new Point3D(0, 1, 0));
        var wz = tx.TransformDirection(new Point3D(0, 0, 1));
        Assert.Equal((0.0, -1.0, 0.0), (wx.X, wx.Y, wx.Z));
        Assert.Equal((1.0, 0.0, 0.0), (wy.X, wy.Y, wy.Z));
        Assert.Equal((0.0, 0.0, 1.0), (wz.X, wz.Y, wz.Z));
    }

    [Fact]
    public void Matching_rotation_and_rotation3d_produce_no_warning()
    {
        var tx = ReferencePlacementTransform.Create(
            position: new Point3D(0, 0, 0),
            scale: 2.0,
            rotationDegrees: -90.0,
            rotation3DAxisX: new Point3D(0, -1, 0),
            rotation3DAxisY: new Point3D(1, 0, 0),
            rotation3DAxisZ: null); // AxisZ derived via cross product

        Assert.Equal("rotation3d", tx.Source);
        Assert.Null(tx.Warning);

        var p = tx.TransformPoint(new Point3D(100, 50, 10));
        // Scaled: (200, 100, 20). World = 200*(0,-1,0) + 100*(1,0,0) + 20*(0,0,1) = (100, -200, 20).
        Assert.Equal(100, p.X);
        Assert.Equal(-200, p.Y);
        Assert.Equal(20, p.Z);
    }

    [Fact]
    public void Disagreeing_rotation_and_rotation3d_prefer_rotation3d_and_warn()
    {
        var tx = ReferencePlacementTransform.Create(
            position: new Point3D(0, 0, 0),
            scale: 1.0,
            rotationDegrees: 45.0,
            rotation3DAxisX: new Point3D(0, -1, 0),
            rotation3DAxisY: new Point3D(1, 0, 0),
            rotation3DAxisZ: new Point3D(0, 0, 1));

        Assert.Equal("rotation3d", tx.Source);
        Assert.NotNull(tx.Warning);
        Assert.Contains("disagree", tx.Warning);
    }

    [Fact]
    public void Falls_back_to_scalar_rotation_when_rotation3d_is_absent_or_identity()
    {
        var noRot3D = ReferencePlacementTransform.Create(
            position: new Point3D(100, 0, 0),
            scale: 1.0,
            rotationDegrees: 90.0);

        Assert.Equal("rotation", noRot3D.Source);
        Assert.Null(noRot3D.Warning);
        var p = noRot3D.TransformPoint(new Point3D(1000, 0, 0));
        Assert.Equal(100, p.X);
        Assert.Equal(1000, p.Y);
        Assert.Equal(0, p.Z);

        var identityRot3D = ReferencePlacementTransform.Create(
            position: new Point3D(0, 0, 0),
            scale: 1.0,
            rotationDegrees: 90.0,
            rotation3DAxisX: new Point3D(1, 0, 0),
            rotation3DAxisY: new Point3D(0, 1, 0),
            rotation3DAxisZ: new Point3D(0, 0, 1));

        Assert.Equal("rotation", identityRot3D.Source);
        Assert.NotNull(identityRot3D.Warning);
        Assert.Contains("disagree", identityRot3D.Warning);
    }

    [Fact]
    public void Supports_general_3d_rotation_about_x_axis()
    {
        // +90° about X: X=(1,0,0), Y=(0,0,1), Z=(0,-1,0)
        var tx = ReferencePlacementTransform.Create(
            position: new Point3D(0, 0, 0),
            scale: 1.0,
            rotationDegrees: 0.0,
            rotation3DAxisX: new Point3D(1, 0, 0),
            rotation3DAxisY: new Point3D(0, 0, 1),
            rotation3DAxisZ: new Point3D(0, -1, 0));

        var p = tx.TransformPoint(new Point3D(10, 20, 30));
        Assert.Equal(10, p.X);
        Assert.Equal(-30, p.Y);
        Assert.Equal(20, p.Z);
    }
}
