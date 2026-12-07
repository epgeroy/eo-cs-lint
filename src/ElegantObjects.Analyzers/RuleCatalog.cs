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
            new FeatureEnvyRule(),
            new NameComplexConditionsRule(),
            new LongMethodRule(),
            new LargeClassRule(),
            new PrimitiveObsessionRule(),
            new LongParameterListRule(),
            new DataClumpsRule(),
            new AlternativeClassesRule(),
            new RefusedBequestRule(),
            new RepeatedTypeSwitchRule(),
            new TemporaryFieldRule(),
            new ParallelInheritanceRule(),
            new CommentedOutCodeRule(),
            new DuplicateCodeRule(),
            new DataClassRule(),
            new DeadCodeRule(),
            new LazyClassRule(),
            new SpeculativeGeneralityRule(),
            new InappropriateIntimacyRule(),
            new IncompleteLibraryClassRule(),
            new MessageChainsRule(),
            new MiddleManRule(),
            new DeepNestingRule(),
            new RepeatedConditionsRule(),
            new DuplicateBranchesRule(),
            new ControlFlagsRule(),
            new ReassignedParametersRule(),
            new MultiPurposeVariablesRule(),
            new MagicNumbersRule(),
            new QuerySideEffectsRule(),
            new PreserveWholeObjectRule());
}
