using Efeu.Runtime.Value;
using SharpCompress.Common;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Efeu.Runtime;

public class EfeuRuntimeClosure(string position, EfeuBehaviourStep step, EfeuRuntimeScope scope)
{
    public readonly string Position = position;
    public readonly EfeuBehaviourStep Step = step;
    public readonly EfeuRuntimeScope Scope = scope;
}

public class EfeuRuntimeScope(ImmutableDictionary<string, EfeuValue> constants, ImmutableDictionary<string, EfeuRuntimeClosure> methods, EfeuRuntimeClosure? loopback)
{
    public readonly ImmutableDictionary<string, EfeuValue> Constants = constants;
    public readonly ImmutableDictionary<string, EfeuRuntimeClosure> Methods = methods;
    public readonly EfeuRuntimeClosure? Loopback = loopback;

    public static readonly EfeuRuntimeScope Empty = new (ImmutableDictionary<string, EfeuValue>.Empty, ImmutableDictionary<string, EfeuRuntimeClosure>.Empty, null);

    public EfeuValue Get(string name)
    {
        return Constants[name];
    }

    public EfeuRuntimeScope With(string name, EfeuValue value)
    {
        return new EfeuRuntimeScope(Constants.SetItem(name, value), Methods, Loopback);
    }

    public EfeuRuntimeScope WithMethod(string name, EfeuBehaviourStep step, string position)
    {
        return new EfeuRuntimeScope(Constants, Methods.SetItem(name, new EfeuRuntimeClosure(position, step, this)), Loopback);
    }

    public EfeuRuntimeScope WithLoopback(EfeuBehaviourStep step, string position)
    {
        if (step.ArgumentName == null)
            throw new InvalidOperationException();
        
        EfeuRuntimeClosure loopback = new EfeuRuntimeClosure(position, step, this);
        return new EfeuRuntimeScope(Constants.SetItem(step.ArgumentName, EfeuArray.Empty), Methods, loopback);
    }

    public EfeuRuntimeScope WithLoopbackIteration(EfeuValue value)
    {
        if (Loopback == null)
            throw new InvalidOperationException();
        
        if (Loopback.Step.ArgumentName == null)
            throw new InvalidOperationException();

        EfeuRuntimeClosure loopback = new EfeuRuntimeClosure(Loopback.Position, Loopback.Step, Loopback.Scope);
        EfeuValue iterator = Constants[Loopback.Step.ArgumentName];
        return new EfeuRuntimeScope(Loopback.Scope.Constants.SetItem(Loopback.Step.ArgumentName, iterator.AsArray().Push(value)), Methods, loopback);
    }
}
