using System.Globalization;
using AtomUI.City.Localization;

namespace AtomSSH.Desktop.Localization;

internal sealed class DesktopStrings(ILocalizationService localization)
{
    internal string Culture { get; private set; } = "en-US";
    internal string Theme { get; set; } = "System";
    internal bool CopyOnSelect { get; set; }
    internal static string ResolveCulture(string? language) => language ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh-CN" : "en-US");
    private IReadOnlyDictionary<string, string> _values = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> Values => _values;
    public string this[string key] => _values[key];

    private static readonly string[] Keys =
    [
        "TerminalTheme", "TerminalSourceProfile", "TerminalSourceGlobal", "TerminalSourceBuiltIn", "InheritTerminal", "TerminalOverrides", "InvalidTerminalEncoding", "InvalidScrollback",
        "CollapseSidebar", "ExpandSidebar", "HostPeerUnavailable", "HostDeletionInProgress",
        "SettingsSaved", "HostSaved", "Deleted", "OperationCompleted", "TransferResumed", "BatchResult", "FileActionFailed",
        "Forwards", "NewRule", "StartRule", "StopRule", "LocalBind", "RemoteBind", "LocalForward", "RemoteForward", "DynamicForward", "SessionRule", "PersistentRule", "AutoForward", "ConnectFirst", "NoRule", "RuleRunning", "RuleStopped", "WorkspaceRules",
        "NetworkPage", "ProxyAssets", "NewProxy", "NoProxy", "TestRoute", "BindProxy", "AffectedHosts", "ReplaceWith", "ProxyDestination", "CopyItem", "NewItem",
        "Language", "FollowSystem", "Appearance", "Light", "Dark", "HideToTray", "RestoreWindow", "CopySelection", "QuickConnect", "SaveAsHost", "HostHistory", "DuplicateHost", "RemoveHost", "ConfirmDelete",
        "DeleteHostCount", "CanDeleteHost", "HostAlreadyRemoved", "HostRefJumpHost", "HostRefNetworkNode", "HostRefMonitorPanel", "HostRefSshSession",
        "HostRefSftpBrowser", "HostRefForwardRule", "HostRefForwardInstance", "HostRefUpload", "HostRefDownload", "HostRefCopySource", "HostRefCopyTarget",
        "Monitoring", "MonitorPanels", "Threshold", "OverrideThreshold", "MonitorHost", "RemoveMonitorHost", "PausePanel", "EventStream", "AwaitingSample",
        "VaultProtection", "VaultPassword", "UnlockVault", "LockVault", "SetPassword", "DisablePassword", "RebuildVault", "ReviewRebuild", "IdleMinutes", "ImportKey", "KeyPassphrase", "RememberPhrase", "KeyFingerprint", "Preview", "ChooseFile",
        "Locked", "Unlocked", "NoMasterPassword", "InvalidPrivateKey", "KeyPhraseRequired", "IncorrectKeyPhrase",
        "ClearCompleted", "Estimating", "Committing", "SeeQueue", "ConnectionDetails", "ServerKeyFingerprint", "TemporaryTerminal",
        "NewGroup", "DeleteGroup", "RenameGroup", "CreateGroup", "GroupActions", "BackToGroups", "GroupDeletePrompt", "GroupNotEmpty",
        "GroupNameUnavailable", "GroupHasHosts", "GroupChanged", "GroupName", "LastResult",
        "Snippets", "SaveSelection", "CommandText", "FillIn", "Execute", "SendPreview", "Sent", "SelectTerminal",
        "CopyClipboard", "SelectionUnavailable",
        "ImportExport", "ImportConfig", "ImportKnownHosts", "ImportPackage", "ExportPackage", "ImportSelected", "Conflict", "Skipped", "NewEntry", "OverwriteExisting", "ImportSummary",
        "ChooseRoute", "TcpProbe", "NotProbed", "ProxyEntry", "JumpEntry", "TargetEndpoint",
        "BackgroundTasks", "UseDefault", "LastSuccessfulSample",
        "TerminalDefaults", "TerminalEncoding", "TerminalFont", "FontSize", "Scrollback", "DataDirectory", "LogDirectory", "ConfirmSnippet", "Availability", "CredentialReady", "CredentialMissingMaterial", "CredentialWrongKind", "NeedsPassphrase",
        "SampleSeconds", "SortBy", "MonitorSummary", "CpuTrend", "ResolveIdentity", "CollectionCommand", "NoSample",
        "KnownHosts", "ForgetKey", "CredentialReferences", "ManageCredential", "ChangePasswordMaterial", "SecretPaste", "ReviewRemoval",
        "DisconnectUsers", "ForwardFilter", "ConfirmDisconnect", "ChooseSession",
        "BatchHosts", "MoveHosts", "DeleteSelected", "SelectedHosts", "AllVisible", "OpenSelected",
        "ReviewDelivery", "DeliveryMissing", "DeliveryPresent", "DeliveredFile",
        "Inventory", "NetworkSpace", "NetworkRole", "AddNode", "RemoveNode", "RouteOnce", "PreviewRoute", "SavedRoute",
        "ChooseForwardSession", "ForwardChangesNextStart", "AllForwardKinds",
        "HostTags", "AllProbes", "ProbeOk", "ProbeFailed", "NoServerTrust", "AllHostRoutes", "ExplicitJump", "ExplicitProxy", "ClearHostFilters",
        "ChangeLogFolder", "ProductVersion", "FileBytes", "FileTime", "FileMode", "DirectoryEmpty",
        "NewWorkspaceTab", "PickConnectionHost", "TabConnecting", "TabNeedsInput", "TabDisconnected",
        "NavHosts", "NavProxy", "CardTerminal", "SshTerminal", "ImportAction", "Groups", "Topology", "SessionInfo", "General", "About", "MoreActions", "CredentialCreate", "VaultSave", "SearchCredential", "SearchProxy", "SaveProxy", "ChainPosition", "Machine", "ProxyLink", "ForwardRules", "StartAll", "StopAll", "SaveStart", "SelectType", "Parameters", "BindSession", "LifetimeLabel", "ForwardGuide", "ForwardTypesHelp", "NewPanel", "PauseSampling", "ResumeSampling", "NoEvents", "NoPanels", "TerminalLabel", "MoreHost", "PanelSettings", "VaultSources", "EditCredential", "CredType", "SourceKey", "UploadKey", "PasteText", "ProxyUsage", "MonitoredHosts", "AvgDelay", "EventRange", "Today", "Last24", "AllEvents", "AllGroups", "Unassigned", "MetricOrder", "MonitorEmpty", "VaultStorage", "VaultSourceHelp", "HostReferenceCount", "CredentialList", "Online", "Offline", "SshKey", "ConnectionAlgorithms", "ExchangeAlgorithm", "HostFingerprint", "ElapsedConnection", "ProxyIntro", "Destination", "RouteSection", "RuleCount", "PortTypeLocalHelp", "PortTypeSocksHelp", "PortTypeRemoteHelp", "NoActiveForwards", "SessionTabs", "OpenTabCount", "TransferSummary", "Workbench", "OpenTerminal", "NewConnection", "Connecting", "Disconnected", "ConnectFailed",
        "Connected", "NoSessions", "Trust", "FirstFingerprint", "ChangedFingerprint", "RejectedFingerprint",
        "OldFingerprint", "NewFingerprint", "TrustRecordChanged", "Disconnect", "CloseTab", "Reconnect",
        "Hosts", "Keychain", "Search", "NewHost", "EditHost",
        "NoHosts", "Name", "Address", "Port", "User", "HostNameColumn", "HostAddressColumn", "HostConnectColumn",
        "Credential", "SelectCredential", "Notes", "Save", "Cancel", "Back",
        "NewCredential", "Password", "NoCredentials", "Saved", "FieldRequired",
        "InvalidPort", "InvalidCredential", "LoadError", "SaveError", "Retry",
        "Close", "SSHHost", "HostDetails", "MissingCredential", "Authentication",
        "PrivateKey", "PrivateKeyWithPassphrase", "KeyboardInteractive", "SelectHost", "JumpHost",
        "Direct", "Group", "Ungrouped", "AllHosts",
        "OpenSftp", "OpenSeparateSftp", "NewSftp", "LocalFiles", "RemoteFiles", "ParentDirectory", "RefreshDirectory",
        "SortAscending", "SortDescending", "DirectoryLocations", "ParentLocations", "RecentLocations", "NoRecentLocations",
        "Transfers", "Upload", "Download", "InvalidLocalName", "Queued", "ExitTitle", "ExitTransfers", "TaskCount",
        "PauseAll", "ResumeAll", "PauseTransfer", "ResumeTransfer", "TransferPaused", "Settings", "TransferSettings",
        "ConcurrentTransfers", "ConflictPolicy", "PolicyRename", "PolicyOverwrite", "PolicyFail", "PositiveNumber",
        "CopyOtherHost", "TargetHost", "TargetFolder", "SubmitCopy",
        "SplitTerminal", "ClosePane",
        "ConfirmFingerprint", "FingerprintPolicy", "TrustFirstUse", "AskEveryConnection",
        "NewFolder", "RenameFile", "DeleteFile", "ConfirmAction", "InvalidFileName", "AlreadyExists", "AvailableBytes", "CapacityUnavailable",
        "CancelTransfer", "TransferPending", "TransferRunning", "TransferSucceeded", "TransferFailed", "TransferCancelled", "TransferInterrupted",
    ];

    public static void Configure(LocalizationOptions options)
    {
        foreach (var name in new[] { "en-US", "zh-CN" })
        {
            options.LanguagePackages.Add(new LanguagePackageDescriptor(
                $"Desktop.{name}", CultureInfo.GetCultureInfo(name), ResourceScope.Host)
            {
                SourceAssembly = typeof(DesktopStrings).Assembly,
                ResourceBaseName = $"Desktop.{name}.locpack.json",
                ProviderKind = LanguagePackageProviderKind.Assembly
            });
        }
    }

    public async Task LoadAsync(string culture, CancellationToken cancellationToken)
    {
        var result = await localization.SetCultureAsync(culture, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            throw new InvalidOperationException("Could not load the desktop language pack.");
        var values = new Dictionary<string, string>();
        foreach (var key in Keys)
        {
            var text = await localization.GetStringAsync(key, cancellationToken).ConfigureAwait(false);
            if (text.IsMissing)
                throw new InvalidOperationException($"Missing desktop resource '{key}'.");
            values.Add(key, text.Value);
        }
        _values = values;
        Culture = culture;
    }
}
