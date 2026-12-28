using Azure.Core;
using Azure.Data.Tables;
using Azure.Identity;
using Mono.Cecil;
using Mono.Cecil.Cil;
using RajFinancial.Architecture.Tests.Fixtures;
using BindingFlags = System.Reflection.BindingFlags;
using ExperimentalAttribute = System.Diagnostics.CodeAnalysis.ExperimentalAttribute;
using ExtensionAttribute = System.Runtime.CompilerServices.ExtensionAttribute;
using MethodInfo = System.Reflection.MethodInfo;

namespace RajFinancial.Architecture.Tests;

/// <summary>
/// Rule fixtures for <see cref="TableStorageCredentialInvariantsTests"/> whose source shape an analyzer flags (a nested
/// method that shares an outer method's name, a factory field that isn't readonly, a use of Azure.Core's evaluation-only
/// configuration-driven surface). Each is emitted into a module built in memory, as instructions equivalent to those
/// the compiler produces for that source (an argument may use the long form of an opcode), so no analyzer warning is
/// suppressed. Nothing is written to or read from disk, and nothing is executed. The rules read names and signatures
/// only and never resolve a reference, so a fixture in an in-memory module is checked exactly like a compiled one.
/// </summary>
internal static class TableStorageInMemoryRuleFixtures
{
    internal const string FactoryHolderName = "ReferencesTheFactoryTwice";
    internal const string NestedHolderName = "Nested";
    internal const string AnotherTypeName = "CallsTheFactoryFromAnotherType";
    internal const string HandOverName = "Create";
    internal const string AlsoHandsItOutName = "AlsoHandsItOut";
    internal const string IdentityFactoryName = "CreateIdentity";
    internal const string EagerCallerName = "CreateEagerly";
    internal const string WritableFactoryName = "KeepsAWritableFactory";
    internal const string ReadonlyFactoryName = "KeepsAReadonlyFactory";
    internal const string InternalFactoryName = "KeepsAnInternalFactory";
    internal const string ConfiguredSurfaceHolderName = "UsesTheConfigurationDrivenSurface";
    internal const string ConfiguredTableClientName = "RegistersAConfiguredTableClient";
    internal const string KeyedConfiguredTableClientName = "RegistersAKeyedConfiguredTableClient";
    internal const string OpenConfiguredClientName = "RegistersAnOpenConfiguredClient";
    internal const string ConfiguredNonTableClientName = "RegistersAConfiguredNonTableClient";
    internal const string ConfiguredCredentialName = "ConfiguresTheCredential";
    internal const string SurfaceTypeTokenName = "NamesTheSurfaceType";
    internal const string SystemAssignedControlName = "UsesTheSystemAssignedIdentity";

    // Azure.Core 1.62's configuration-driven surface, as reflection prints each public method of the SDK's own
    // type; pinned here, apart from the names the rules match, so that both are checked against the referenced SDK.
    // An Azure.Core upgrade that changes the surface fails ConfigurationDrivenSurface_ShouldMatchTheReferencedSdk. To
    // re-pin, read the new SDK's release notes for the surface, update these signatures and the names the rules match
    // to the methods it reports, and keep every configured client registration and credential read banned. A release
    // that no longer marks the surface SCME0002 fails the same check, because nothing then has that shape: find the
    // surface by its pinned type name instead, and keep the same ban.
    internal const string UnkeyedRegistrationSignature =
        "System.ClientModel.Primitives.IClientBuilder AddAzureClient[TClient,TSettings](Microsoft.Extensions.Hosting.IHostApplicationBuilder, System.String)";
    internal const string KeyedRegistrationSignature =
        "System.ClientModel.Primitives.IClientBuilder AddKeyedAzureClient[TClient,TSettings](Microsoft.Extensions.Hosting.IHostApplicationBuilder, System.String, System.String)";
    internal const string CredentialSettingsSignature =
        "System.ClientModel.Primitives.CredentialSettings GetAzureCredentialSettings(Microsoft.Extensions.Configuration.IConfiguration, System.String)";
    internal static readonly string[] PinnedConfigurationSurfaceSignatures =
    [
        "T GetAzureClientSettings[T](Microsoft.Extensions.Configuration.IConfiguration, System.String)",
        "T GetAzureClientSettings[T](Microsoft.Extensions.Configuration.IConfiguration, System.String, System.ClientModel.Primitives.CredentialResolver[])",
        "T GetAzureClientSettings[T](Microsoft.Extensions.Configuration.IConfiguration, System.String, System.Collections.Generic.IEnumerable`1[System.ClientModel.Primitives.CredentialResolver], System.Action`1[Microsoft.Extensions.Configuration.IConfigurationSection])",
        CredentialSettingsSignature,
        "System.ClientModel.Primitives.CredentialSettings GetAzureCredentialSettings(Microsoft.Extensions.Configuration.IConfiguration, System.String, System.ClientModel.Primitives.CredentialResolver[])",
        "System.ClientModel.Primitives.CredentialSettings GetAzureCredentialSettings(Microsoft.Extensions.Configuration.IConfiguration, System.String, System.Collections.Generic.IEnumerable`1[System.ClientModel.Primitives.CredentialResolver], System.Action`1[Microsoft.Extensions.Configuration.IConfigurationSection])",
        "Microsoft.Extensions.DependencyInjection.IServiceCollection AddAzureCredentialResolver(Microsoft.Extensions.DependencyInjection.IServiceCollection)",
        "Microsoft.Extensions.Hosting.IHostApplicationBuilder AddAzureCredentialResolver(Microsoft.Extensions.Hosting.IHostApplicationBuilder)",
        UnkeyedRegistrationSignature,
        "System.ClientModel.Primitives.IClientBuilder AddAzureClient[TClient,TSettings](Microsoft.Extensions.Hosting.IHostApplicationBuilder, System.String, System.Action`1[TSettings])",
        KeyedRegistrationSignature,
        "System.ClientModel.Primitives.IClientBuilder AddKeyedAzureClient[TClient,TSettings](Microsoft.Extensions.Hosting.IHostApplicationBuilder, System.String, System.String, System.Action`1[TSettings])",
    ];

    private const string MODULE_NAME = "TableStorageInMemoryRuleFixtures";
    private const string NAMESPACE = "RajFinancial.Architecture.Tests.Fixtures.InMemory";
    private const string FACTORY_FIELD_NAME = "createInner";
    private const string INNER_GETTER_NAME = "get_Inner";
    private const string FACTORY_PARAMETER_NAME = "createInner";
    private const string CONSTRUCTOR_NAME = ".ctor";
    private const string EVALUATION_ONLY_DIAGNOSTIC_ID = "SCME0002";
    private const string SETTINGS_TYPE_NAME = "ConfiguredSettings";
    private const string BIND_CORE_METHOD_NAME = "BindCore";
    private const string NON_TABLE_CLIENT_TYPE_NAME = "INonTableClient";
    private const string CLIENT_GENERIC_PARAMETER_NAME = "TClient";
    private const string BUILDER_PARAMETER_NAME = "builder";
    private const string CONFIGURATION_PARAMETER_NAME = "configuration";
    private const string SECTION_PARAMETER_NAME = "section";
    // A fictitious section and service key of the fixtures' own.
    private const string FIXTURE_SECTION = "ExampleFakeTables";
    private const string FIXTURE_SERVICE_KEY = "examplefake";
    private const string FIXTURE_CREDENTIAL_SECTION = "ExampleFakeCredential";

    private const MethodAttributes STATIC_METHOD =
        MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig;
    private const TypeAttributes STATIC_CLASS =
        TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit;

    /// <summary>
    /// <c>ReferencesTheFactoryTwice</c> hands its identity factory over once (<c>Create</c>), then hands the same
    /// factory out from a second method (<c>AlsoHandsItOut</c>) and from a nested method that shares the first one's
    /// simple name (<c>Nested.Create</c>; only the exact signature tells the two apart). <c>CallsTheFactoryFromAnotherType</c>
    /// calls the factory from a different type, which a scan limited to the first type and its nested types would miss.
    /// </summary>
    internal static ModuleDefinition FactoryReferencedFromSeveralPlaces()
    {
        var module = ModuleDefinition.CreateModule(MODULE_NAME, ModuleKind.Dll);
        var tokenCredential = module.ImportReference(typeof(TokenCredential));
        var factoryDelegate = module.ImportReference(typeof(Func<TokenCredential>));
        var holder = AddType(module, FactoryHolderName);
        var nested = new TypeDefinition(
            string.Empty,
            NestedHolderName,
            TypeAttributes.NestedAssembly | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            module.TypeSystem.Object);
        holder.NestedTypes.Add(nested);
        var another = AddType(module, AnotherTypeName);

        // new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)
        var identityFactory = AddStaticMethod(holder, IdentityFactoryName, tokenCredential);
        var identity = typeof(ManagedIdentityCredential).GetConstructor([typeof(ManagedIdentityId)])!;
        Emit(identityFactory, (OpCodes.Call, module.ImportReference(SystemAssignedGetter)), (OpCodes.Newobj, module.ImportReference(identity)));

        // new KeepsTheFactory(new Func<TokenCredential>(CreateIdentity))
        var keepsTheFactory = typeof(TableStorageRuleFixtures.KeepsTheFactory);
        var wrapper = keepsTheFactory.GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, [typeof(Func<TokenCredential>)])!;
        var handOver = AddStaticMethod(holder, HandOverName, module.ImportReference(keepsTheFactory));
        EmitFactoryDelegate(handOver, identityFactory, (OpCodes.Newobj, module.ImportReference(wrapper)));

        // new Func<TokenCredential>(CreateIdentity), from the holder and from the nested type
        EmitFactoryDelegate(AddStaticMethod(holder, AlsoHandsItOutName, factoryDelegate), identityFactory);
        EmitFactoryDelegate(AddStaticMethod(nested, HandOverName, factoryDelegate), identityFactory);

        // ReferencesTheFactoryTwice.CreateIdentity()
        Emit(AddStaticMethod(another, EagerCallerName, tokenCredential), (OpCodes.Call, identityFactory));
        return module;
    }

    /// <summary>
    /// Two wrappers that differ only in whether their factory field is readonly: each constructor stores the
    /// handed-over factory, unmodified, in a <c>Func&lt;TokenCredential&gt;</c> field, and <c>Inner</c> invokes it, as
    /// <see cref="TableStorageRuleFixtures.KeepsTheFactory"/> does. A field that isn't readonly could be replaced after
    /// construction; the writable field is the point.
    /// </summary>
    internal static ModuleDefinition WrappersWithAndWithoutAReadonlyFactory()
    {
        var module = ModuleDefinition.CreateModule(MODULE_NAME, ModuleKind.Dll);
        AddWrapper(module, ReadonlyFactoryName, FieldAttributes.Private | FieldAttributes.InitOnly);
        AddWrapper(module, WritableFactoryName, FieldAttributes.Private);
        return module;
    }

    /// <summary>
    /// Two wrappers that differ only in whether their readonly factory field is private: built exactly like
    /// <see cref="WrappersWithAndWithoutAReadonlyFactory"/>'s readonly wrapper, one with a private field and one
    /// with an internal field. Any type in the assembly could read an internal field and hand the factory out; the
    /// internal field is the point.
    /// </summary>
    internal static ModuleDefinition WrappersWithAPrivateAndAnInternalFactory()
    {
        var module = ModuleDefinition.CreateModule(MODULE_NAME, ModuleKind.Dll);
        AddWrapper(module, ReadonlyFactoryName, FieldAttributes.Private | FieldAttributes.InitOnly);
        AddWrapper(module, InternalFactoryName, FieldAttributes.Assembly | FieldAttributes.InitOnly);
        return module;
    }

    /// <summary>
    /// The public static extension classes of the resolved Azure.Core that are evaluation-only (SCME0002), found from
    /// the SDK's metadata by that shape, never by name, so the names the rules match are checked against the SDK rather
    /// than used to find it. Reflection reads metadata only; no member of the surface is invoked.
    /// </summary>
    internal static Type[] EvaluationOnlyExtensionClasses() =>
        typeof(ManagedIdentityCredential).Assembly.GetExportedTypes()
            .Where(t => t is { IsAbstract: true, IsSealed: true }
                && Attribute.GetCustomAttribute(t, typeof(ExperimentalAttribute)) is ExperimentalAttribute
                {
                    DiagnosticId: EVALUATION_ONLY_DIAGNOSTIC_ID,
                }
                && t.IsDefined(typeof(ExtensionAttribute), inherit: false))
            .ToArray();

    /// <summary>The public static methods of <paramref name="surface"/>, as reflection prints them.</summary>
    internal static string[] PublicStaticSignatures(Type surface) =>
        PublicStaticMethods(surface).Select(m => m.ToString()!).ToArray();

    /// <summary>The names of the public static methods of <paramref name="surface"/>.</summary>
    internal static string[] PublicStaticMethodNames(Type surface) =>
        PublicStaticMethods(surface).Select(m => m.Name).Distinct().ToArray();

    /// <summary>
    /// <c>UsesTheConfigurationDrivenSurface</c> uses Azure.Core's evaluation-only configuration-driven surface as
    /// compiled C# would: <c>builder.AddAzureClient&lt;TableServiceClient, ConfiguredSettings&gt;(section)</c>, its keyed
    /// <c>TableClient</c> form, the same registration of an open client type <c>TClient</c> (which could be a Table
    /// client) and of a non-Table client (<c>INonTableClient</c>), <c>configuration.GetAzureCredentialSettings(section)</c>
    /// and <c>typeof(ConfigurationExtensions)</c>. <c>ConfiguredSettings</c> is the settings type such source declares
    /// (Azure.Data.Tables has none of its own). <c>UsesTheSystemAssignedIdentity</c> discards
    /// <c>typeof(ManagedIdentityId)</c> and returns <c>ManagedIdentityId.SystemAssigned</c>; it is the compliant control,
    /// with a type token that is not the surface's. The surface and its methods are the SDK's own, picked by their shape
    /// and pinned signatures.
    /// </summary>
    internal static ModuleDefinition ConfigurationDrivenSurface()
    {
        var surface = EvaluationOnlyExtensionClasses().Single();
        var unkeyed = SurfaceMethod(surface, UnkeyedRegistrationSignature);
        var keyed = SurfaceMethod(surface, KeyedRegistrationSignature);
        var credentialSettings = SurfaceMethod(surface, CredentialSettingsSignature);

        var module = ModuleDefinition.CreateModule(MODULE_NAME, ModuleKind.Dll);
        var settings = AddSettingsType(module, unkeyed.GetGenericArguments()[1]);
        var nonTableClient = new TypeDefinition(
            NAMESPACE, NON_TABLE_CLIENT_TYPE_NAME, TypeAttributes.NotPublic | TypeAttributes.Interface | TypeAttributes.Abstract);
        module.Types.Add(nonTableClient);
        var holder = AddType(module, ConfiguredSurfaceHolderName);

        AddRegistration(holder, ConfiguredTableClientName, unkeyed, _ => module.ImportReference(typeof(TableServiceClient)),
            settings, FIXTURE_SECTION);
        AddRegistration(holder, KeyedConfiguredTableClientName, keyed, _ => module.ImportReference(typeof(TableClient)),
            settings, FIXTURE_SERVICE_KEY, FIXTURE_SECTION);
        AddRegistration(holder, OpenConfiguredClientName, unkeyed, AddClientParameter, settings, FIXTURE_SECTION);
        AddRegistration(holder, ConfiguredNonTableClientName, unkeyed, _ => nonTableClient, settings, FIXTURE_SECTION);

        var configured = AddStaticMethod(holder, ConfiguredCredentialName, module.ImportReference(credentialSettings.ReturnType));
        configured.Parameters.Add(new ParameterDefinition(
            CONFIGURATION_PARAMETER_NAME, ParameterAttributes.None, module.ImportReference(credentialSettings.GetParameters()[0].ParameterType)));
        EmitCall(configured, module.ImportReference(credentialSettings), FIXTURE_CREDENTIAL_SECTION);

        // ldtoken ConfigurationExtensions; call Type.GetTypeFromHandle; ret
        var typeToken = AddStaticMethod(holder, SurfaceTypeTokenName, module.ImportReference(typeof(Type)));
        var il = typeToken.Body.GetILProcessor();
        il.Emit(OpCodes.Ldtoken, module.ImportReference(surface));
        il.Emit(OpCodes.Call, module.ImportReference(typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!));
        il.Emit(OpCodes.Ret);

        // The control discards typeof(ManagedIdentityId) before it returns ManagedIdentityId.SystemAssigned, so it also
        // holds a type token, one that is not the surface.
        var control = AddStaticMethod(holder, SystemAssignedControlName, module.ImportReference(typeof(ManagedIdentityId)));
        var controlIl = control.Body.GetILProcessor();
        controlIl.Emit(OpCodes.Ldtoken, module.ImportReference(typeof(ManagedIdentityId)));
        controlIl.Emit(OpCodes.Call, module.ImportReference(typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!));
        controlIl.Emit(OpCodes.Pop);
        controlIl.Emit(OpCodes.Call, module.ImportReference(SystemAssignedGetter));
        controlIl.Emit(OpCodes.Ret);
        return module;
    }

    private static MethodInfo SystemAssignedGetter =>
        typeof(ManagedIdentityId).GetProperty(nameof(ManagedIdentityId.SystemAssigned))!.GetMethod!;

    private static MethodInfo[] PublicStaticMethods(Type surface) =>
        surface.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);

    private static MethodInfo SurfaceMethod(Type surface, string signature) =>
        PublicStaticMethods(surface).Single(m => m.ToString() == signature);

    // The settings type the source declares: an internal sealed ConfiguredSettings deriving from ClientSettings, with the
    // implicit public constructor and an empty override of BindCore.
    private static TypeDefinition AddSettingsType(ModuleDefinition module, Type settingsParameter)
    {
        var clientSettings = settingsParameter.GetGenericParameterConstraints().Single(c => c.IsClass);
        var settings = new TypeDefinition(
            NAMESPACE,
            SETTINGS_TYPE_NAME,
            TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            module.ImportReference(clientSettings));
        module.Types.Add(settings);

        var constructor = new MethodDefinition(
            CONSTRUCTOR_NAME,
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
            module.TypeSystem.Void);
        settings.Methods.Add(constructor);
        var baseConstructor = clientSettings.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)!;
        var il = constructor.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, module.ImportReference(baseConstructor));
        il.Emit(OpCodes.Ret);

        var baseBindCore = clientSettings.GetMethod(BIND_CORE_METHOD_NAME, BindingFlags.Instance | BindingFlags.NonPublic)!;
        var bindCore = new MethodDefinition(
            BIND_CORE_METHOD_NAME, MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.HideBySig, module.TypeSystem.Void);
        bindCore.Parameters.Add(new ParameterDefinition(
            SECTION_PARAMETER_NAME, ParameterAttributes.None, module.ImportReference(baseBindCore.GetParameters()[0].ParameterType)));
        settings.Methods.Add(bindCore);
        bindCore.Body.GetILProcessor().Emit(OpCodes.Ret);
        return settings;
    }

    // A static method of the holder that takes the host builder and calls the registration, closed over the client type
    // and ConfiguredSettings, with the literal arguments, as compiled C# does.
    private static void AddRegistration(
        TypeDefinition holder,
        string name,
        MethodInfo registration,
        Func<MethodDefinition, TypeReference> client,
        TypeReference settings,
        params string[] arguments)
    {
        var module = holder.Module;
        var method = AddStaticMethod(holder, name, module.ImportReference(registration.ReturnType));
        method.Parameters.Add(new ParameterDefinition(
            BUILDER_PARAMETER_NAME, ParameterAttributes.None, module.ImportReference(registration.GetParameters()[0].ParameterType)));
        var call = new GenericInstanceMethod(module.ImportReference(registration));
        call.GenericArguments.Add(client(method));
        call.GenericArguments.Add(settings);
        EmitCall(method, call, arguments);
    }

    // The registering method's own type parameter: <TClient> where TClient : class
    private static GenericParameter AddClientParameter(MethodDefinition method)
    {
        var client = new GenericParameter(CLIENT_GENERIC_PARAMETER_NAME, method)
        {
            Attributes = GenericParameterAttributes.ReferenceTypeConstraint,
        };
        method.GenericParameters.Add(client);
        return client;
    }

    // ldarg.0; ldstr each argument; call target; ret
    private static void EmitCall(MethodDefinition method, MethodReference target, params string[] arguments)
    {
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        foreach (var argument in arguments)
            il.Emit(OpCodes.Ldstr, argument);
        il.Emit(OpCodes.Call, target);
        il.Emit(OpCodes.Ret);
    }

    private static void AddWrapper(ModuleDefinition module, string name, FieldAttributes fieldAttributes)
    {
        var wrapper = new TypeDefinition(
            NAMESPACE, name, TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, module.TypeSystem.Object);
        module.Types.Add(wrapper);
        var factoryType = module.ImportReference(typeof(Func<TokenCredential>));
        var factory = new FieldDefinition(FACTORY_FIELD_NAME, fieldAttributes, factoryType);
        wrapper.Fields.Add(factory);

        var constructor = new MethodDefinition(
            CONSTRUCTOR_NAME,
            MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
            module.TypeSystem.Void);
        constructor.Parameters.Add(new ParameterDefinition(FACTORY_PARAMETER_NAME, ParameterAttributes.None, factoryType));
        wrapper.Methods.Add(constructor);
        var il = constructor.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, module.ImportReference(typeof(object).GetConstructor(Type.EmptyTypes)!));
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, factory);
        il.Emit(OpCodes.Ret);

        var getter = new MethodDefinition(
            INNER_GETTER_NAME,
            MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName,
            module.ImportReference(typeof(TokenCredential)));
        wrapper.Methods.Add(getter);
        var invoke = typeof(Func<TokenCredential>).GetMethod(nameof(Func<TokenCredential>.Invoke))!;
        il = getter.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, factory);
        il.Emit(OpCodes.Callvirt, module.ImportReference(invoke));
        il.Emit(OpCodes.Ret);
    }

    private static TypeDefinition AddType(ModuleDefinition module, string name)
    {
        var type = new TypeDefinition(NAMESPACE, name, STATIC_CLASS, module.TypeSystem.Object);
        module.Types.Add(type);
        return type;
    }

    private static MethodDefinition AddStaticMethod(TypeDefinition type, string name, TypeReference returnType)
    {
        var method = new MethodDefinition(name, STATIC_METHOD, returnType);
        type.Methods.Add(method);
        return method;
    }

    // ldnull; ldftn factory; newobj Func<TokenCredential>(object, IntPtr); then the rest; ret
    private static void EmitFactoryDelegate(
        MethodDefinition method, MethodReference factory, params (OpCode OpCode, MethodReference Operand)[] then)
    {
        var module = method.Module;
        var delegateConstructor = typeof(Func<TokenCredential>).GetConstructor([typeof(object), typeof(IntPtr)])!;
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ldftn, factory);
        il.Emit(OpCodes.Newobj, module.ImportReference(delegateConstructor));
        foreach (var (opCode, operand) in then)
            il.Emit(opCode, operand);
        il.Emit(OpCodes.Ret);
    }

    private static void Emit(MethodDefinition method, params (OpCode OpCode, MethodReference Operand)[] instructions)
    {
        var il = method.Body.GetILProcessor();
        foreach (var (opCode, operand) in instructions)
            il.Emit(opCode, operand);
        il.Emit(OpCodes.Ret);
    }
}
