namespace IncidentHero.IntegrationTests.Support;

// One lab shared by the test classes that only read from it: they never change the stubbed
// provider, and each uses its own accounts and payments, so they can't disturb each other. Classes
// that change the provider take an IClassFixture<AppHostFixture> of their own instead. Classes in
// a collection run one after another, so sharing saves lab starts (CPU, memory and containers)
// rather than wall-clock time.
[CollectionDefinition]
public sealed class SharedLab : ICollectionFixture<AppHostFixture>;
