using System.Collections.Immutable;
using ElegantObjects.Analyzers.Rules;

namespace ElegantObjects.Analyzers;

public static class RuleCatalog
{
    public static ImmutableArray<IElegantObjectsRule> Rules { get; } =
        ImmutableArray.Create<IElegantObjectsRule>(
            new AvoidGettersRule(),
            new AvoidPublicStaticLiteralsRule(),
            new AvoidSettersRule(),
            new ClassMustHaveStateRule(),
            new FinalClassesOnlyRule(),
            new MaxFieldsPerClassRule(),
            new NoExtraPublicMethodsRule(),
            new NoNullableReturnsRule(),
            new NoStaticMethodsRule(),
            new NoTryCatchInTestsRule(),
            new NoTypeIntrospectionRule(),
            new PreferImmutableObjectsRule(),
            new PrivateFieldsRequiredRule(),
            new PublicMethodsOnlyRule(),
            new SinglePrimaryConstructorRule(),
            new SkipRequiresReasonRule(),
            new TestMustAssertRule(),
            new FeatureEnvyRule());
}
