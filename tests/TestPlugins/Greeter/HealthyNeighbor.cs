using Contract;

namespace Greeter;

public sealed class HealthyNeighbor
    : IThrowsABrokenException, IThrowsWithoutAMessage, IThrowsInAStaticConstructor, IThrowsABrokenExceptionInAStaticConstructor;
