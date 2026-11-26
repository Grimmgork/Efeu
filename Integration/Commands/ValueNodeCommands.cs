using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Efeu.Integration.Entities;
using Efeu.Integration.Persistence;
using Efeu.Integration.Utils;
using Efeu.Integration.Utils.Serialization;
using Efeu.Runtime.Value;

namespace Efeu.Integration.Commands;

public class ValueNodeCommands
{
    private IEfeuUnitOfWork unitOfWork;
    private IValueNodeQueries valueNodeQueries;
    private ValueNodeContext nodeContext;
    
    public ValueNodeCommands(IEfeuUnitOfWork unitOfWork, IValueNodeQueries valueNodeQueries, ValueNodeContext nodeContext)
    {
        this.unitOfWork = unitOfWork;
        this.valueNodeQueries = valueNodeQueries;
        this.nodeContext = nodeContext;
    }
    
    public async Task<EfeuValueHash[]> WriteAsync(EfeuValue[] values)
    {
        await unitOfWork.BeginAsync();
        EfeuValueHash[] result = await nodeContext.WriteAsync(values);
        await unitOfWork.CompleteAsync();
        return result;
    }
    
    public async Task<EfeuValue[]> ReadAsync(EfeuValueHash[] hashes)
    {
        EfeuValue[] values = await nodeContext.ReadAsync(hashes);
        return values;
    }
    
    public Task CleanupAsync()
    {
        return valueNodeQueries.CleanupAsync();
    }
}