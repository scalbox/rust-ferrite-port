// Ferrite's ConfigurableJoint lacks xDrive, yDrive and zDrive, although its PhysX joint has the
// linear drives: this component applies them through ConfigurableJoint.Drive, the method Ferrite
// uses for the angular drives. Ferrite rebuilds the native joint now and then (a new connected
// body, the object enabled again) without them, so while a drive pushes, the component checks
// at every physics step whether the native joint changed, and applies the drives again. A drive
// with no spring and no damper pushes nothing, as on Unity, and adds no component; a drive equal
// to the current one changes nothing. Rebuilt by Convert-PluginToFerrite.ps1.

public sealed class FerriteLinearDrive : global::Ferrite.MonoBehaviour
{
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.ConfigurableJoint, FerriteLinearDrive> Drives =
        new global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.ConfigurableJoint, FerriteLinearDrive>();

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
            return global::Ferrite.ConfigurableJoint.NewDrive;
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

            drives = joint.gameObject.AddComponent<FerriteLinearDrive>();
            drives._joint = joint;
            drives._x = global::Ferrite.ConfigurableJoint.NewDrive;
            drives._y = global::Ferrite.ConfigurableJoint.NewDrive;
            drives._z = global::Ferrite.ConfigurableJoint.NewDrive;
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
        var native = _joint._px;
        if (!native.IsValid)
        {
            return;
        }

        if (native.Handle != _appliedTo)
        {
            ApplyAll(native);
            return;
        }

        global::Ferrite.ConfigurableJoint.Drive(native, axis, Read(axis));
    }

    private void ApplyAll(global::Ferrite.PhysX.PxJoint native)
    {
        global::Ferrite.ConfigurableJoint.Drive(native, global::Ferrite.PhysX.PxD6Drive.X, _x);
        global::Ferrite.ConfigurableJoint.Drive(native, global::Ferrite.PhysX.PxD6Drive.Y, _y);
        global::Ferrite.ConfigurableJoint.Drive(native, global::Ferrite.PhysX.PxD6Drive.Z, _z);
        _appliedTo = native.Handle;
    }

    private void FixedUpdate()
    {
        if (_joint == null)
        {
            global::Ferrite.Object.Destroy(this);
            return;
        }

        var native = _joint._px;
        if (native.IsValid && native.Handle != _appliedTo)
        {
            ApplyAll(native);
        }
    }
}
