namespace flagboard.apphost.tests;

/// <summary>Every AppHost test shares one <see cref="AppHostFixture"/>: starting the AppHost takes minutes.</summary>
[CollectionDefinition(Name)]
public sealed class AppHostCollection : ICollectionFixture<AppHostFixture>
{
    public const string Name = "AppHost";
}
