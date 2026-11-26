using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Efeu.Integration.Persistence;
using Efeu.Integration.Utils.Serialization;
using Efeu.Runtime.Value;

namespace Efeu.Integration.Commands;

public class ValueNodeContext
{
    private readonly EfeuValueDeserializerOptions deserializerOptions;
    private readonly EfeuValueSerializerOptions serializerOptions;
    private readonly IValueNodeQueries valueNodeQueries;
    private readonly Dictionary<EfeuValueHash, EfeuValue> hashToValue = [];
    private readonly IEfeuUnitOfWork unitOfWork;
    
    public ValueNodeContext(IEfeuUnitOfWork unitOfWork, IValueNodeQueries valueNodeQueries)
    {
        this.unitOfWork = unitOfWork;
        this.valueNodeQueries = valueNodeQueries;
        this.serializerOptions = new()
        {
            Writer = new EfeuValueBinaryWriter(),
            Hasher = new Sha256EfeuValueHasher()
        };
        
        this.deserializerOptions = new()
        {
            Reader = new EfeuValueBinaryReader(),
        };
    }
    
    public async Task<EfeuValue[]> ReadAsync(EfeuValueHash[] hashes)
    {
        EfeuValue[] values = new EfeuValue[hashes.Length];
        List<EfeuValueHash> missing = [];
        List<int> indexes = [];
        int i = 0;
        foreach (EfeuValueHash hash in hashes)
        {
            if (hashToValue.TryGetValue(hash, out EfeuValue value))
            {
                values[i] = value;
            }
            else
            {
                missing.Add(hash);
                indexes.Add(i);
            }
            i++;
        }
        
        
        // TODO optimize inline values to not be sent to database
        EfeuValueSerializationResult result = await valueNodeQueries.ReadAsync(missing.ToArray());
        EfeuValue[] loaded = EfeuValueDeserializer.Deserialize(result, deserializerOptions);

        for (int j = 0; j < loaded.Length; j++)
        {
            values[indexes[j]] = loaded[j];
        }
        
        return values;
    }

    public IValueNodeWriter BeginWrite()
    {
        return new ValueNodeWriter(this);
    }
    
    public async Task<EfeuValueHash[]> WriteAsync(EfeuValue[] values)
    {
        IValueNodeWriter writer = new ValueNodeWriter(this);
        EfeuValueHash[] result = writer.Add(values);
        await writer.WriteAsync();
        return result;
    }
    
    private class ValueNodeWriter : IValueNodeWriter
    {
        private readonly EfeuValueSerializer serializer;
        private readonly ValueNodeContext context;

        public ValueNodeWriter(ValueNodeContext context)
        {
            this.context = context;
            this.serializer = new EfeuValueSerializer(context.serializerOptions);
        }

        public EfeuValueHash[] Add(EfeuValue[] values)
        {
            EfeuValueHash[] hashes = serializer.Serialize(values);
            for (int i = 0; i < hashes.Length; i++)
            {
                context.hashToValue.Add(hashes[i], values[i]);
            }
            return hashes;
        }

        public EfeuValueHash Add(EfeuValue value)
        {
            return serializer.Serialize([value])[0];
        }
        
        public Task WriteAsync()
        {
            EfeuValueSerializationResult result = serializer.Flush();
            return context.valueNodeQueries.WriteAsync(result);
        }
    }
}

public interface IValueNodeWriter
{
    public EfeuValueHash[] Add(EfeuValue[] values);

    public EfeuValueHash Add(EfeuValue value);

    public Task WriteAsync();
}