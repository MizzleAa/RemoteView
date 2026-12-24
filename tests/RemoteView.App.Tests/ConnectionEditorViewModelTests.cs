using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

public sealed class ConnectionEditorViewModelTests
{
    private static ConnectionEditorViewModel NewEditor(TestApp app, Guid? parentId = null)
    {
        var editor = app.CreateEditor();
        editor.InitializeNew(parentId);
        return editor;
    }

    private static ConnectionEditorViewModel EditEditor(TestApp app, Guid id)
    {
        var editor = app.CreateEditor();
        editor.InitializeEdit(id);
        return editor;
    }

    private static ConnectionNode Saved(TestApp app, Guid id) =>
        Assert.IsType<ConnectionNode>(app.Store.Saved.Nodes.Single(node => node.Id == id));

    [Fact]
    public async Task Save_NameAndHostEmpty_ShowsRequiredErrorsAndSavesNothing()
    {
        var app = new TestApp();
        var editor = NewEditor(app);

        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(Strings.Validation_NameRequired, editor.GetFirstError(nameof(editor.Name)));
        Assert.Equal(Strings.Validation_HostRequired, editor.GetFirstError(nameof(editor.Host)));
        Assert.Equal(0, app.Catalog.Count);
        Assert.Equal(0, app.Store.SaveCount);
    }

    [Fact]
    public void Validate_NewForm_ShowsNoErrorsUntilTouchedOrSaved()
    {
        var editor = NewEditor(new TestApp());

        Assert.False(editor.HasErrors);
        editor.Host = "bad host";

        Assert.Equal(Strings.Validation_HostInvalid, editor.GetFirstError(nameof(editor.Host)));
        Assert.Null(editor.GetFirstError(nameof(editor.Name)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    public void Validate_PortOutOfRange_ShowsRangeError(string port)
    {
        var editor = NewEditor(new TestApp());

        editor.PortText = port;

        Assert.Equal(string.Format(Strings.Validation_PortRange, 1, 65535), editor.GetFirstError(nameof(editor.PortText)));
    }

    [Fact]
    public void Validate_PortNotNumber_ShowsNumberError()
    {
        var editor = NewEditor(new TestApp());

        editor.PortText = "33a9";

        Assert.Equal(Strings.Validation_Number, editor.GetFirstError(nameof(editor.PortText)));
    }

    [Fact]
    public async Task Save_FixedResolutionOutOfRange_ShowsDisplayErrorAndSelectsDisplay()
    {
        var app = new TestApp();
        var editor = NewEditor(app);
        editor.Name = "web";
        editor.Host = "web.contoso.test";
        editor.Display.IsInherited = false;
        editor.Display.SizeMode = DisplaySizeMode.Fixed;
        editor.Display.WidthText = "100";

        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(EditorSection.Display, editor.SelectedSection);
        Assert.Equal(
            string.Format(Strings.Validation_ResolutionRange, 200, 8192),
            editor.Display.GetFirstError(nameof(DisplaySectionViewModel.WidthText)));
        Assert.Equal(0, app.Store.SaveCount);
    }

    [Fact]
    public async Task Save_NewConnection_MapsFieldsToModel()
    {
        var app = TestApp.WithSample();
        var editor = NewEditor(app, TestApp.Development);
        editor.Name = "  web-02 ";
        editor.Host = " web-02.contoso.test ";
        editor.PortText = "3390";
        editor.Description = "보조 웹";
        editor.Credentials.Choice = CredentialChoice.Direct;
        editor.Credentials.UserName = "admin";
        editor.Credentials.Domain = "CONTOSO";
        editor.Resources.IsInherited = false;
        editor.Resources.Clipboard = false;
        editor.Resources.AllDrives = true;
        editor.Security.IsInherited = false;
        editor.Security.AdminSession = true;

        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.True(editor.Result);
        var node = Saved(app, editor.SavedConnectionId!.Value);
        Assert.Equal("web-02", node.Name);
        Assert.Equal("web-02.contoso.test", node.Host);
        Assert.Equal(3390, node.Port);
        Assert.Equal("보조 웹", node.Description);
        Assert.Equal(TestApp.Development, node.ParentId);
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "admin", Domain = "CONTOSO" }, node.Settings.Credentials);
        Assert.Null(node.Settings.Display);
        Assert.Equal(ResourceSettings.Default with { Clipboard = false, Drives = DriveRedirection.All }, node.Settings.Resources);
        Assert.Equal(SecuritySettings.Default with { AdminSession = true }, node.Settings.Security);
    }

    [Theory]
    [InlineData("server01:3390", "server01", 3390)]
    [InlineData("[fe80::1]:3391", "fe80::1", 3391)]
    public async Task Save_PortTypedIntoTheHost_IsMovedToThePortField(string typed, string host, int port)
    {
        var app = new TestApp();
        var editor = NewEditor(app);
        editor.Name = "split";
        editor.Host = typed;
        Assert.NotNull(editor.GetFirstError(nameof(editor.Host)));

        await editor.PrimaryCommand.ExecuteAsync(null);

        var node = Saved(app, editor.SavedConnectionId!.Value);
        Assert.Equal(host, node.Host);
        Assert.Equal(port, node.Port);
    }

    [Fact]
    public async Task Save_TypedPassword_IsProtectedAndPlaintextDropped()
    {
        var app = new TestApp();
        var editor = NewEditor(app);
        editor.Name = "secure";
        editor.Host = "secure.contoso.test";
        editor.Credentials.Choice = CredentialChoice.Direct;
        editor.Credentials.Password = DummySecrets.Password;

        await editor.PrimaryCommand.ExecuteAsync(null);

        var password = Saved(app, editor.SavedConnectionId!.Value).Settings.Credentials!.Password!;
        Assert.Equal(FakeCredentialProtector.Scheme, password.Scheme);
        Assert.DoesNotContain(DummySecrets.Password, password.Data, StringComparison.Ordinal);
        Assert.Equal(DummySecrets.Password, app.Protector.Unprotect(password));
        Assert.Equal(1, app.Protector.ProtectCalls);
        Assert.Equal(string.Empty, editor.Credentials.Password);
    }

    [Fact]
    public async Task Save_StoredPasswordUntouched_KeepsSecretWithoutDecrypting()
    {
        var app = TestApp.WithSample();
        var original = ((ConnectionNode)app.Catalog.Find(TestApp.Web01)!).Settings.Credentials!.Password;
        var editor = EditEditor(app, TestApp.Web01);
        Assert.True(editor.Credentials.HasStoredPassword);
        Assert.Equal(string.Empty, editor.Credentials.Password);

        editor.Description = "변경";
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(original, Saved(app, TestApp.Web01).Settings.Credentials!.Password);
        Assert.Equal(0, app.Protector.UnprotectCalls);
        Assert.Equal(0, app.Protector.ProtectCalls);
    }

    [Fact]
    public async Task Save_StoredPasswordRemoved_ClearsSecret()
    {
        var app = TestApp.WithSample();
        var editor = EditEditor(app, TestApp.Web01);

        editor.Credentials.RemoveStoredPasswordCommand.Execute(null);
        await editor.PrimaryCommand.ExecuteAsync(null);

        var credentials = Saved(app, TestApp.Web01).Settings.Credentials!;
        Assert.Equal(CredentialMode.Direct, credentials.Mode);
        Assert.Null(credentials.Password);
        Assert.Equal("admin", credentials.UserName);
    }

    [Fact]
    public async Task Save_PromptMode_KeepsUserNameButNoPassword()
    {
        var app = TestApp.WithSample();
        var editor = EditEditor(app, TestApp.Web01);

        editor.Credentials.Choice = CredentialChoice.Prompt;
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(
            new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "admin", Domain = "CONTOSO" },
            Saved(app, TestApp.Web01).Settings.Credentials);
    }

    [Fact]
    public async Task Save_InheritedCredentialsUntouched_StayInherited()
    {
        var app = TestApp.WithSample();
        var editor = EditEditor(app, TestApp.Db01);

        editor.Name = "db-01-renamed";
        await editor.PrimaryCommand.ExecuteAsync(null);

        var node = Saved(app, TestApp.Db01);
        Assert.Equal("db-01-renamed", node.Name);
        Assert.Null(node.Settings.Credentials);
        Assert.True(node.Settings.IsEmpty);
    }

    [Fact]
    public void InitializeNew_InFolderWithDisplayOverride_ShowsInheritedValuesAndOrigin()
    {
        var app = TestApp.WithSample();

        var editor = NewEditor(app, TestApp.Lab);

        Assert.True(editor.Display.IsInherited);
        Assert.False(editor.Display.IsEditable);
        Assert.Equal(string.Format(Strings.Editor_OriginFolder, "개발"), editor.Display.OriginCaption);
        Assert.Equal(DisplaySizeMode.Fixed, editor.Display.SizeMode);
        Assert.Equal("1600", editor.Display.WidthText);
        Assert.Equal(Strings.Editor_OriginDefaults, editor.Resources.OriginCaption);
    }

    [Fact]
    public void SelectedFolder_Changed_RefreshesInheritedValues()
    {
        var app = TestApp.WithSample();
        var editor = NewEditor(app);
        Assert.Equal(DisplaySizeMode.FitToPane, editor.Display.SizeMode);

        editor.SelectedFolder = editor.Folders.Single(folder => folder.Id == TestApp.Development);

        Assert.Equal(DisplaySizeMode.Fixed, editor.Display.SizeMode);
        Assert.Equal(string.Format(Strings.Editor_OriginFolder, "개발"), editor.Display.OriginCaption);
    }

    [Fact]
    public async Task Save_SectionOverriddenThenInheritedAgain_StoresNoGroup()
    {
        var app = TestApp.WithSample();
        var editor = EditEditor(app, TestApp.Build01);
        editor.Display.IsInherited = false;
        editor.Display.ColorDepth = ColorDepth.Bpp16;

        editor.Display.IsInherited = true;
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.Null(Saved(app, TestApp.Build01).Settings.Display);
        Assert.Equal(DisplaySizeMode.Fixed, editor.Display.SizeMode);
    }

    [Fact]
    public void Folders_ListTopLevelThenFolderPaths()
    {
        var editor = NewEditor(TestApp.WithSample());

        Assert.Equal(
            [Strings.Editor_RootFolder, "운영", "개발", "개발" + Strings.Editor_FolderPathSeparator + "실험실"],
            editor.Folders.Select(folder => folder.Label));
    }

    [Fact]
    public void IsDirty_SetByEdits_NotByLoading()
    {
        var app = TestApp.WithSample();
        var editor = EditEditor(app, TestApp.Web01);
        Assert.False(editor.IsDirty);

        editor.Security.IsInherited = false;

        Assert.True(editor.IsDirty);
    }

    [Fact]
    public void OnClosed_DropsTypedPassword()
    {
        var editor = NewEditor(new TestApp());
        editor.Credentials.Choice = CredentialChoice.Direct;
        editor.Credentials.Password = DummySecrets.Password;

        editor.OnClosed();

        Assert.Equal(string.Empty, editor.Credentials.Password);
    }

    [Fact]
    public void Save_ReadOnlyCatalog_IsDisabled()
    {
        var app = new TestApp(loadFailure: new Core.Abstractions.DataStoreException("broken"));

        var editor = NewEditor(app);

        Assert.False(editor.PrimaryCommand.CanExecute(null));
    }
}
