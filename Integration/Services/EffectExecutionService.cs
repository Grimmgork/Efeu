using Efeu.Integration.Commands;
using Efeu.Integration.Entities;
using Efeu.Integration.Foreign;
using Efeu.Integration.Persistence;
using Efeu.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Efeu.Integration.Utils.Serialization;
using Efeu.Runtime.Value;

namespace Efeu.Integration.Services;

internal class EffectExecutionService : IHostedService
{
    private readonly IServiceScopeFactory scopeFactory;
    private readonly CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();

    private Task work = Task.CompletedTask;

    public EffectExecutionService(IServiceScopeFactory scopeFactory)
    {
        this.scopeFactory = scopeFactory;
    }

    //public async Task Test()
    //{
    //    using var scope = scopeFactory.CreateScope();
    //    IEfeuUnitOfWork unitOfWork = scope.ServiceProvider.GetRequiredService<IEfeuUnitOfWork>();
        
    //    await unitOfWork.BeginAsync();
    //    await unitOfWork.LockAsync("Test");
    //    Console.WriteLine("ENTER");
    //    await Task.Delay(2000);
    //    Console.WriteLine("EXIT");
    //    await unitOfWork.CompleteAsync();
    //}

    public Task StartAsync(CancellationToken cancellationToken)
    {
        CancellationToken token = cancellationTokenSource.Token;

        List<Task> workers = new List<Task>();
        for (int i = 0; i < 10; i++)
        {
            workers.Add(Task.Run(async () =>
            {
                Guid workerId = Guid.NewGuid();
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        using var scope = scopeFactory.CreateScope();
                        int execution = await ExecuteEffect(scope.ServiceProvider, workerId, token);
                        if (execution == 0)
                        {
                            await Task.Delay(1000, cancellationToken);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (ex is not OperationCanceledException)
                        {
                            Console.WriteLine(ex);
                            await Task.Delay(2000, cancellationToken);
                        }
                    }
                }
            }));
        }

        work = Task.WhenAll(workers);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationTokenSource.Cancel();
        return work;
    }

    private async Task<int> ExecuteEffect(IServiceProvider services, Guid workerId, CancellationToken token)
    {
        IEffectQueries effectQueries = services.GetRequiredService<IEffectQueries>();
        IEffectCommands effectCommands = services.GetRequiredService<IEffectCommands>();
        IEfeuUnitOfWork unitOfWork = services.GetRequiredService<IEfeuUnitOfWork>();
        IEfeuEffectProvider effectProvider = services.GetRequiredService<IEfeuEffectProvider>();
        ValueNodeContext valueNodeContext = services.GetRequiredService<ValueNodeContext>();
        
        EffectEntity? effect = await FindAndLockEffect(effectQueries, workerId, token);
        if (effect is null)
            return 0;

        await unitOfWork.ResetAsync();
        
        EfeuValue[] deserialized = await valueNodeContext.ReadAsync([effect.Input]);
        DateTimeOffset executionTime = DateTime.Now;
        try
        {
            if (effect.Tag == EfeuMessageTag.Effect)
            {
                IEfeuEffect? effectInstance = effectProvider.TryGetEffect(effect.Type);
                if (effectInstance is null)
                    throw new Exception($"Unknown effect '{effect.Type}'.");
                
                EfeuEffectExecutionContext context = new EfeuEffectExecutionContext(effect.Id, effect.CorrelationId, executionTime, effect.Times, deserialized[0]);

                await effectInstance.RunAsync(context, token);
                
                EfeuValueHash[] serialized = await valueNodeContext.WriteAsync([context.Output]);
                await effectQueries.CompleteEffectWithResultAndUnlockAsync(workerId, effect.Id, DateTime.Now, serialized[0]);
            }
            else
            {
                await unitOfWork.BeginAsync();
                
                EfeuMessage message = effect.MapToEfeuMessage(deserialized[0]);

                await effectCommands.SendMessageDeduplicatedAsync(message);
                await effectQueries.CompleteEffectAndUnlockAsync(workerId, effect.Id, executionTime);
                await unitOfWork.CompleteAsync();
            }
        }
        catch (Exception ex)
        {
            await unitOfWork.ResetAsync();

            Console.WriteLine(ex.ToString());
            await effectQueries.FaultEffectAndUnlockAsync(workerId, effect.Id, executionTime, ex.ToString());
        }

        return 1;
    }

    private async Task<EffectEntity?> FindAndLockEffect(IEffectQueries effectQueries, Guid workerId, CancellationToken token)
    {
        Guid[] candidateIds = await effectQueries.GetRunningEffectsNotLockedAsync();
        EffectEntity? effect = null;
        foreach (Guid candidateId in candidateIds)
        {
            DateTimeOffset timestamp = DateTime.Now;
            if (await effectQueries.LockEffectAsync(candidateId, workerId, TimeSpan.FromSeconds(30)) > 0)
            {
                effect = await effectQueries.GetByIdAsync(candidateId);
                if (effect is not null)
                    break;
            }
        }
        return effect;
    }
}
