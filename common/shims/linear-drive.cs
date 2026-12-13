// Ferrite's ConfigurableJoint lacks xDrive, yDrive and zDrive, although its PhysX joint has the
// linear drives: this component applies them with PxJoint.SetDrive, as Ferrite does for the
// angular drives. The native joint is the only part Ferrite does not expose (Joint._px, an
// internal field): it is read by reflection, so the plugin compiles the same on Oxide, which
// publicizes Ferrite's assemblies, and on Carbon, which does not; if a Ferrite update renames
// the field, the first drive set says so with an exception. Ferrite rebuilds the native joint
// now and then (a new connected body, the object enabled again) without the linear drives, so
// while a drive pushes, the component checks at every physics step whether the native joint
// changed, and applies the drives again. A drive with no spring and no damper pushes nothing,
// as on Unity, and adds no component; a drive equal to the current one changes nothing.
// Rebuilt by Convert-PluginToFerrite.ps1.

public sealed class FerriteLinearDrive : global::Ferrite.MonoBehaviour
{
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.ConfigurableJoint, FerriteLinearDrive> Drives =
        new global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.ConfigurableJoint, FerriteLinearDrive>();

    private static readonly global::System.Reflection.FieldInfo NativeJoint =
        typeof(global::Ferrite.Joint).GetField("_px", global::System.Reflection.BindingFlags.Instance | global::System.Reflection.BindingFlags.NonPublic);

    private global::Ferrite.ConfigurableJoint _joint;

    private global::Ferrite.JointDrive _x;

    private global::Ferrite.JointDrive _y;

    private global::Ferrite.JointDrive _z;

    // Native joint the drives were last applied to: a different one means Ferrite rebuilt it.
    private global::System.IntPtr _appliedTo;

    public static global::Ferrite.JointDrive Get(global::Ferrite.ConfigurableJoint joint, global::Ferrite.PhysX.PxD6Drive axis)
    {
        var drives = Find(joint);
        if (drives == null)
        {
            return NewDrive();
        }

        return drives.Read(axis);
    }

    public static void Set(global::Ferrite.ConfigurableJoint joint, global::Ferrite.PhysX.PxD6Drive axis, global::Ferrite.JointDrive drive)
    {
        var drives = Find(joint);
        if (drives == null)
        {
            if (IsIdle(drive))
            {
                return;
            }

            if (NativeJoint == null || NativeJoint.FieldType != typeof(global::Ferrite.PhysX.PxJoint))
            {
                throw new global::System.MissingFieldException("Ferrite.Joint", "_px");
            }

            drives = joint.gameObject.AddComponent<FerriteLinearDrive>();
            drives._joint = joint;
            drives._x = NewDrive();
            drives._y = NewDrive();
            drives._z = NewDrive();
            Drives.AddOrUpdate(joint, drives);
        }

        if (Same(drives.Read(axis), drive))
        {
            return;
        }

        drives.Write(axis, drive);
        drives.Apply(axis);
        drives.enabled = !IsIdle(drives._x) || !IsIdle(drives._y) || !IsIdle(drives._z);
    }

    // The drive a new ConfigurableJoint has, on Unity and on Ferrite alike.
    private static global::Ferrite.JointDrive NewDrive()
    {
        var drive = new global::Ferrite.JointDrive();
        drive.maximumForce = 3.4028233E+38f;
        return drive;
    }

    private static FerriteLinearDrive Find(global::Ferrite.ConfigurableJoint joint)
    {
        FerriteLinearDrive drives;
        if (Drives.TryGetValue(joint, out drives) && drives != null)
        {
            return drives;
        }

        return null;
    }

    private static bool IsIdle(global::Ferrite.JointDrive drive)
    {
        return drive.positionSpring == 0f && drive.positionDamper == 0f;
    }

    private static bool Same(global::Ferrite.JointDrive a, global::Ferrite.JointDrive b)
    {
        return a.positionSpring == b.positionSpring
               && a.positionDamper == b.positionDamper
               && a.maximumForce == b.maximumForce
               && a.useAcceleration == b.useAcceleration;
    }

    // What Ferrite's ConfigurableJoint does for its own drives: a force limit that is not
    // positive becomes 0.
    private static void Drive(global::Ferrite.PhysX.PxJoint native, global::Ferrite.PhysX.PxD6Drive axis, global::Ferrite.JointDrive drive)
    {
        var maximumForce = drive.maximumForce > 0f ? drive.maximumForce : 0f;
        native.SetDrive(axis, drive.positionSpring, drive.positionDamper, maximumForce, drive.useAcceleration);
    }

    private global::Ferrite.PhysX.PxJoint Native()
    {
        return (global::Ferrite.PhysX.PxJoint)NativeJoint.GetValue(_joint);
    }

    private global::Ferrite.JointDrive Read(global::Ferrite.PhysX.PxD6Drive axis)
    {
        if (axis == global::Ferrite.PhysX.PxD6Drive.X)
        {
            return _x;
        }

        if (axis == global::Ferrite.PhysX.PxD6Drive.Y)
        {
            return _y;
        }

        return _z;
    }

    private void Write(global::Ferrite.PhysX.PxD6Drive axis, global::Ferrite.JointDrive drive)
    {
        if (axis == global::Ferrite.PhysX.PxD6Drive.X)
        {
            _x = drive;
        }
        else if (axis == global::Ferrite.PhysX.PxD6Drive.Y)
        {
            _y = drive;
        }
        else
        {
            _z = drive;
        }
    }

    // One axis on the current native joint, or all three if Ferrite rebuilt it meanwhile.
    // Without a native joint yet, FixedUpdate applies them once it exists.
    private void Apply(global::Ferrite.PhysX.PxD6Drive axis)
    {
        var native = Native();
        if (!native.IsValid)
        {
            return;
        }

        if (native.Handle != _appliedTo)
        {
            ApplyAll(native);
            return;
        }

        Drive(native, axis, Read(axis));
    }

    private void ApplyAll(global::Ferrite.PhysX.PxJoint native)
    {
        Drive(native, global::Ferrite.PhysX.PxD6Drive.X, _x);
        Drive(native, global::Ferrite.PhysX.PxD6Drive.Y, _y);
        Drive(native, global::Ferrite.PhysX.PxD6Drive.Z, _z);
        _appliedTo = native.Handle;
    }

    private void FixedUpdate()
    {
        if (_joint == null)
        {
            global::Ferrite.Object.Destroy(this);
            return;
        }

        var native = Native();
        if (native.IsValid && native.Handle != _appliedTo)
        {
            ApplyAll(native);
        }
    }
}
