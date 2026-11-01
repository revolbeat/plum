namespace Revolbeat.Plum.Core;

/// <summary>A marker that serves as a trigger condition for a code analyzer.</summary>
public interface IPlumClientContractBase { }

public interface IPlumClientContractBase<in THost> : IPlumClientContractBase
    where THost : IPlumHostContractBase { }
