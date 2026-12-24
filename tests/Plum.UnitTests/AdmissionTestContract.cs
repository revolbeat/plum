using MemoryPack;
using Revolbeat.Plum.Core;
using Revolbeat.Plum.Core.CompilerServices;

namespace Plum.UnitTests;

[PlumContract("plum.test.admission.client", 1, typeof(AdmissionTestContext))]
public interface IAdmissionTestClient : IPlumClientContractBase<IAdmissionTestHost>
{
    [PlumOperation(1)]
    Task SendAsync(AdmissionTestRequest request, CancellationToken cancellationToken = default);
}

[PlumContract("plum.test.admission.host", 1, typeof(AdmissionTestContext))]
public interface IAdmissionTestHost : IPlumHostContractBase
{
    [PlumOperation(1)]
    Task NotifyAsync(CancellationToken cancellationToken = default);
}

[MemoryPackSerializable<AdmissionTestRequest>(FormatterType = typeof(AdmissionTestFormatter))]
[MemoryPackSerializable<int>]
public partial class AdmissionTestContext : MemoryPackSerializerContext;

[MemoryPackable]
public sealed partial record AdmissionTestRequest(int Value)
{
    [MemoryPackIgnore]
    public Action? BeforeSerialize { get; init; }
}

[PlumFormatterSchema(1, typeof(int))]
public sealed class AdmissionTestFormatter : MemoryPackFormatter<AdmissionTestRequest>
{
    public override void Serialize<TBufferWriter>(
        ref MemoryPackWriter<TBufferWriter> writer,
        scoped ref AdmissionTestRequest? value
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        value.BeforeSerialize?.Invoke();
        writer.WriteValue(value.Value);
    }

    public override void Deserialize(
        ref MemoryPackReader reader,
        scoped ref AdmissionTestRequest? value
    ) => value = new(reader.ReadValue<int>());
}
