// Ferrite lacks Rigidbody.maxLinearVelocity: this component keeps the cap and applies it before
// every physics step. Unity applies it inside the solver, so during a single step the body can
// exceed the cap by what it gains in that step, and the next step brings it back. While there is
// no cap the component is switched off, and a cap equal to the current one changes nothing.
// Rebuilt by Convert-PluginToFerrite.ps1.

public sealed class FerriteMaxLinearVelocity : global::Ferrite.MonoBehaviour
{
    // Unity's default for Rigidbody.maxLinearVelocity: in practice, no cap.
    public const float NoLimit = 1e16f;

    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.Rigidbody, FerriteMaxLinearVelocity> Limiters =
        new global::System.Runtime.CompilerServices.ConditionalWeakTable<global::Ferrite.Rigidbody, FerriteMaxLinearVelocity>();

    private global::Ferrite.Rigidbody _body;

    private float _limit = NoLimit;

    private float _limitSquared = NoLimit * NoLimit;

    public static float Get(global::Ferrite.Rigidbody body)
    {
        var limiter = Find(body);
        if (limiter == null)
        {
            return NoLimit;
        }

        return limiter._limit;
    }

    public static void Set(global::Ferrite.Rigidbody body, float limit)
    {
        if (limit < 0f)
        {
            limit = 0f;
        }

        var limiter = Find(body);
        if (limiter == null)
        {
            if (limit >= NoLimit)
            {
                return;
            }

            limiter = body.gameObject.AddComponent<FerriteMaxLinearVelocity>();
            limiter._body = body;
            Limiters.AddOrUpdate(body, limiter);
        }

        if (limiter._limit == limit)
        {
            return;
        }

        limiter._limit = limit;
        limiter._limitSquared = limit * limit;
        limiter.enabled = limit < NoLimit;
    }

    private static FerriteMaxLinearVelocity Find(global::Ferrite.Rigidbody body)
    {
        FerriteMaxLinearVelocity limiter;
        if (Limiters.TryGetValue(body, out limiter) && limiter != null)
        {
            return limiter;
        }

        return null;
    }

    private void FixedUpdate()
    {
        if (_body == null)
        {
            global::Ferrite.Object.Destroy(this);
            return;
        }

        if (_body.isKinematic)
        {
            return;
        }

        var velocity = _body.linearVelocity;
        if (velocity.sqrMagnitude > _limitSquared)
        {
            _body.linearVelocity = velocity.normalized * _limit;
        }
    }
}
