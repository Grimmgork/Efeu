using Efeu.Integration.Entities;
using Efeu.Integration.Persistence;
using Efeu.Runtime;
using Efeu.Runtime.Value;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Efeu.Integration.Utils.Serialization;

namespace Efeu.Integration.Commands;

internal class EffectCommands : IEffectCommands
{
    private readonly IEfeuUnitOfWork unitOfWork;
    private readonly IEffectQueries effectQueries;

    private readonly ITriggerQueries triggerQueries;
    private readonly IBehaviourQueries behaviourQueries;
    private readonly IDeduplicationKeyCommands deduplicationKeyCommands;
    private readonly ValueNodeContext nodeContext;

    public EffectCommands(IEffectQueries effectQueries, IEfeuUnitOfWork unitOfWork, ITriggerCommands triggerCommands,
        ITriggerQueries triggerQueries, IBehaviourQueries behaviourQueries,
        IDeduplicationKeyCommands deduplicationKeyCommands, ValueNodeContext nodeContext)
    {
        this.effectQueries = effectQueries;
        this.unitOfWork = unitOfWork;
        this.triggerQueries = triggerQueries;
        this.behaviourQueries = behaviourQueries;
        this.deduplicationKeyCommands = deduplicationKeyCommands;
        this.nodeContext = nodeContext;
    }

    public async Task CreateEffect(EfeuMessage message)
    {
        await unitOfWork.BeginAsync();
        IValueNodeWriter writer = nodeContext.BeginWrite();
        EffectEntity effectEntity = message.MapToEffectEntity(writer);
        await effectQueries.CreateAsync(effectEntity);
        await writer.WriteAsync();
        await unitOfWork.CompleteAsync();
    }

    public Task NudgeEffect(Guid id)
    {
        return effectQueries.NudgeEffectAsync(id);
    }

    public Task SuspendEffect(Guid id, DateTimeOffset timestamp)
    {
        return effectQueries.SuspendEffectAsync(id, timestamp);
    }

    public async Task SkipEffect(Guid id, DateTimeOffset timestamp, EfeuValue output = default)
    {
        IValueNodeWriter writer = nodeContext.BeginWrite();
        await effectQueries.CompleteSuspendedEffectAsync(id, timestamp, writer.Add(output));
        await writer.WriteAsync();
    }

    public Task AbortEffect(Guid id)
    {
        return effectQueries.AbortEffectAsync(id);
    }

    public async Task RunImmediate(EfeuBehaviourStep[] steps, Guid definitionVersionId, DateTimeOffset timestamp)
    {
        await unitOfWork.BeginAsync();
        await unitOfWork.LockAsync("Trigger");
        EfeuRuntime runtime = EfeuRuntime.Run(steps, definitionVersionId, timestamp);
        await ProcessMessagesAsync(runtime.Messages.ToArray(), runtime.Triggers.ToArray());
        await unitOfWork.CompleteAsync();
    }

    public async Task SendMessageAsync(EfeuMessage message)
    {
        if (message.Id == Guid.Empty)
        {
            throw new Exception("message id is empty.");
        }

        if (message.Timestamp == DateTimeOffset.MinValue)
        {
            message.Timestamp = DateTime.Now;
        }

        if (message.CorrelationId == Guid.Empty)
        {
            message.CorrelationId = Guid.NewGuid();
        }

        await unitOfWork.BeginAsync();
        await unitOfWork.LockAsync("Trigger");

        if (!await deduplicationKeyCommands.TryInsertAsync(message.Id, message.Timestamp))
        {
            await unitOfWork.CompleteAsync();
            return;
        }

        await SendMessageDeduplicatedAsync(message);
        await unitOfWork.CompleteAsync();
    }

    public async Task SendMessagesAsync(EfeuMessage[] messages)
    {
        // validate
        // deduplicate
        
    }

    public async Task SendMessageDeduplicatedAsync(EfeuMessage message)
    {
        if (message.Id == Guid.Empty)
        {
            message.Id = Guid.NewGuid();
        }

        if (message.Timestamp == DateTimeOffset.MinValue)
        {
            message.Timestamp = DateTime.Now;
        }

        if (message.CorrelationId == Guid.Empty)
        {
            message.CorrelationId = Guid.NewGuid();
        }
        
        if (message.Tag == EfeuMessageTag.Effect)
        {
            await CreateEffect(message);
        }
        else
        {
            await unitOfWork.BeginAsync();
            await unitOfWork.LockAsync("Trigger");
            await ProcessMessagesAsync([message], []);
            await unitOfWork.CompleteAsync();
        }
    }

    private async Task ProcessMessagesAsync(EfeuMessage[] messages, EfeuTrigger[] additionalTriggers)
    {
        TriggerEntity[] allTriggerEntities = await triggerQueries.GetAllAsync();
        TriggerMatchContext triggerMatchContext = new TriggerMatchContext(allTriggerEntities, behaviourQueries,
            nodeContext, additionalTriggers);

        int iterations = 0;
        Stack<EfeuMessage> messageStack = new Stack<EfeuMessage>(messages);
        List<EfeuMessage> effects = new List<EfeuMessage>();

        while (messageStack.TryPop(out EfeuMessage? message))
        {
            if (message.Tag == EfeuMessageTag.Effect)
            {
                effects.Add(message);
            }
            else
            {
                iterations++;
                if (iterations > 50)
                    throw new Exception($"infinite loop detected! ({iterations} iterations)");

                EfeuTrigger[] matchingTriggers = await triggerMatchContext.GetMatchingTriggersAsync(message);
                foreach (EfeuTrigger trigger in matchingTriggers)
                {
                    EfeuRuntime runtime = EfeuRuntime.RunTrigger(trigger, message);
                    triggerMatchContext.Apply(runtime);

                    foreach (EfeuMessage newMessage in runtime.Messages)
                        messageStack.Push(newMessage);
                }
            }
        }
        
        IValueNodeWriter valueNodeWriter = nodeContext.BeginWrite();

        List<TriggerEntity> createdTriggers = [];
        foreach (EfeuTrigger trigger in triggerMatchContext.CreatedTriggers)
        {
            createdTriggers.Add(trigger.MapToTriggerEntity(valueNodeWriter));
        }

        List<EffectEntity> createdEffects = [];
        foreach (EfeuMessage message in effects)
        {
            createdEffects.Add(message.MapToEffectEntity(valueNodeWriter));
        }

        await triggerQueries.DetatchByMatterBulkAsync(triggerMatchContext.ResolvedMatters.ToArray());
        await triggerQueries.DetatchByGroupBulkAsync(triggerMatchContext.CompletedGroups.ToArray());
        await triggerQueries.CreateBulkAsync(createdTriggers.ToArray());
        await effectQueries.CreateBulkAsync(createdEffects.ToArray());
        await valueNodeWriter.WriteAsync();
    }
}