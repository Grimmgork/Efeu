using Efeu.Runtime.Value;
using SharpCompress.Common;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Efeu.Runtime;

public class EfeuRuntimeClosure
{
    public readonly string Position;

    public readonly EfeuBehaviourStep Step;

    public readonly EfeuRuntimeScope Scope;

    public EfeuRuntimeClosure(string position, EfeuBehaviourStep step, EfeuRuntimeScope scope)
    {
        this.Position = position;
        this.Step = step;
        this.Scope = scope;
    }
}

public class EfeuRuntimeScope
{
    public readonly ImmutableDictionary<string, EfeuValue> Constants;
    public readonly ImmutableDictionary<string, EfeuRuntimeClosure> Methods;
    public readonly EfeuRuntimeClosure? Loopback;

    public static readonly EfeuRuntimeScope Empty = new EfeuRuntimeScope(ImmutableDictionary<string, EfeuValue>.Empty);

    public EfeuRuntimeScope(ImmutableDictionary<string, EfeuValue> constants)
    {
        this.Constants = constants;
        this.Methods = [];
    }

    public EfeuRuntimeScope(ImmutableDictionary<string, EfeuValue> constants, EfeuRuntimeClosure? loopback, ImmutableDictionary<string, EfeuRuntimeClosure> methods)
    {
        this.Constants = constants;
        this.Loopback = loopback;
        this.Methods = methods;
    }

    public EfeuValue Get(string name)
    {
        return Constants[name];
    }

    public EfeuRuntimeScope With(string name, EfeuValue value)
    {
        return new EfeuRuntimeScope(Constants.SetItem(name, value), Loopback, Methods);
    }

    public EfeuRuntimeScope PushMethod(string name, EfeuBehaviourStep step, string position)
    {
        return new EfeuRuntimeScope(Constants, Loopback, Methods.SetItem(name, new EfeuRuntimeClosure(position, step, this)));
    }

    public EfeuRuntimeScope PushLoopback(EfeuBehaviourStep step, string position)
    {
        if (step.ArgumentName == null)
            throw new InvalidOperationException();
        
        EfeuRuntimeClosure loopback = new EfeuRuntimeClosure(position, step, this);
        return new EfeuRuntimeScope(Constants.SetItem(step.ArgumentName, EfeuArray.Empty), loopback, Methods);
    }

    public EfeuRuntimeScope PushLoopbackIteration(EfeuValue value)
    {
        if (Loopback == null)
            throw new InvalidOperationException();
        
        if (Loopback.Step.ArgumentName == null)
            throw new InvalidOperationException();

        EfeuRuntimeClosure loopback = new EfeuRuntimeClosure(Loopback.Position, Loopback.Step, Loopback.Scope);
        EfeuValue iterator = Constants[Loopback.Step.ArgumentName];
        return new EfeuRuntimeScope(Loopback.Scope.Constants.SetItem(Loopback.Step.ArgumentName, iterator.AsArray().Push(value)), loopback, Methods);
    }
}
