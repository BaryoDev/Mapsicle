namespace AutoMapper.Extensions.ExpressionMapping.Properties;

internal static class Resources
{
    public const string cannotCreateBinaryExpressionFormat = "Cannot create a binary expression for the following pair.  Node: {0}, Type: {1} and Node: {2}, Type: {3}.";
    public const string cantRemapExpression = "Can't remap expression";
    public const string customResolversNotSupported = "Custom resolvers are not supported for expression mapping.";
    public const string expressionMapValueTypeMustMatchFormat = "The source and destination types must be the same for expression mapping between literal types. Source Type: {0}, Source Description: {1}, Destination Type: {2}, Destination Property: {3}.";
    public const string includeExpressionTooComplex = "The Include value-type expression uses multiple sibling navigation objects \"{0}\", \"{1}\" and is too complex to translate.";
    public const string invalidArgumentCount = "Source and destination must have the same number of arguments.";
    public const string invalidExpErr = "Invalid expression type for this operation.";
    public const string makeParentTypesMatchForMembersOfLiteralsFormat = "For members of literal types, use IMappingExpression.ForMember() to make the parent property types an exact match. Parent Source Type: {0}, Parent Destination Type: {1}, Full Member Name \"{2}\".";
    public const string mappedMemberIsChildOfTheParameterFormat = "The mapped member {0} is of type {1} and a child of the parameter type {2}.  No reference type (parent of) {0} is available to map as an include.";
    public const string mapperInfoDictionaryIsNull = "Mapper Info dictionary cannot be null.";
    public const string mustBeExpressions = "Arguments must be expressions.";
    public const string srcMemberCannotBeNullFormat = "SourceMember cannot be null. Source Type: {0}, Destination Type: {1}, Property: {2}.";
    public const string typeMappingsDictionaryIsNull = "Type Mappings dictionary cannot be null.";
}
