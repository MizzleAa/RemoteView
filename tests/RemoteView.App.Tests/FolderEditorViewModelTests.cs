using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// CM-08 folder editor (M4 §2, §4.8): own and inherited groups with their origins, the "상위 설정 사용" switch, saving only
/// the folder's settings, and what the connections below it resolve afterwards.
/// </summary>
public sealed class FolderEditorViewModelTests
{
    private static FolderEditorViewModel Edit(TestApp app, Guid folderId)
    {
        var editor = app.CreateFolderEditor();
        editor.InitializeEdit(folderId);
        return editor;
    }

    private static FolderNode Saved(TestApp app, Guid id) =>
        Assert.IsType<FolderNode>(app.Store.Saved.Nodes.Single(node => node.Id == id));

    [Fact]
    public void Load_OwnAndInheritedGroups()
    {
        var app = TestApp.WithSample();

        var development = Edit(app, TestApp.Development);
        var lab = Edit(app, TestApp.Lab);

        // 개발 overrides the display itself; everything else comes from the defaults.
        Assert.Equal("개발", development.Name);
        Assert.False(development.Display.IsInherited);
        Assert.Equal(DisplaySizeMode.Fixed, development.Display.SizeMode);
        Assert.Equal("1600", development.Display.WidthText);
        Assert.True(development.Resources.IsInherited);
        Assert.Equal(Strings.Editor_OriginDefaults, development.Resources.OriginCaption);
        Assert.Equal(CredentialChoice.Inherit, development.Credentials.Choice);
        Assert.Equal(Strings.Editor_OriginDefaults, development.Credentials.InheritedOrigin);

        // 실험실 (inside 개발) inherits that display, shown read-only with its origin.
        Assert.True(lab.Display.IsInherited);
        Assert.False(lab.Display.IsEditable);
        Assert.Equal(string.Format(Strings.Editor_OriginFolder, "개발"), lab.Display.OriginCaption);
        Assert.Equal(DisplaySizeMode.Fixed, lab.Display.SizeMode);
        Assert.Equal("900", lab.Display.HeightText);
    }

    [Fact]
    public void Basic_ShowsWhereTheFolderIsAndWhatItHolds()
    {
        var app = TestApp.WithSample();

        var development = Edit(app, TestApp.Development);
        var lab = Edit(app, TestApp.Lab);

        Assert.Equal(Strings.Editor_RootFolder, development.Location);
        Assert.Equal(string.Format(Strings.FolderEditor_ContentsFormat, 2, 1), development.Contents);
        Assert.Equal("개발", lab.Location);
        Assert.Equal(string.Format(Strings.FolderEditor_ContentsFormat, 1, 0), lab.Contents);
        Assert.Equal(Strings.FolderEditor_Title, lab.Title);
        Assert.Equal("Modal.FolderEditor", lab.AutomationId);
        Assert.Equal("Modal.FolderEditor.Display", lab.Display.AutomationPrefix);
    }

    [Fact]
    public void InheritSwitch_Off_StartsFromTheInheritedValues_On_ShowsThemAgain()
    {
        var editor = Edit(TestApp.WithSample(), TestApp.Lab);

        editor.Display.IsInherited = false;
        Assert.True(editor.Display.IsEditable);
        Assert.Equal("1600", editor.Display.WidthText);
        editor.Display.WidthText = "1280";
        Assert.True(editor.IsDirty);

        editor.Display.IsInherited = true;

        Assert.Equal("1600", editor.Display.WidthText);
        Assert.Null(editor.BuildFolder(protectPassword: false).Settings.Display);
    }

    [Fact]
    public async Task Save_ChangesOnlyTheFolderSettings()
    {
        var protector = new FakeCredentialProtector();
        var document = TestApp.SampleDocument(protector);
        var experience = ExperienceSettings.Default with { AutoReconnect = false };
        var gateway = GatewaySettings.Default with { Usage = GatewayUsage.Always, Host = "gw.contoso.test" };
        var index = document.Nodes.FindIndex(node => node.Id == TestApp.Operations);
        document.Nodes[index] = ((FolderNode)document.Nodes[index]) with
        {
            Settings = new SettingsOverrides { Experience = experience, Gateway = gateway },
        };
        var app = new TestApp(document);
        var editor = Edit(app, TestApp.Operations);

        editor.Name = "  운영 서버  ";
        editor.Security.IsInherited = false;
        editor.Security.AdminSession = true;
        editor.Credentials.Choice = CredentialChoice.Prompt;
        editor.Credentials.UserName = "operator";
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.True(editor.Result);
        var folder = Saved(app, TestApp.Operations);
        Assert.Equal("운영 서버", folder.Name);
        Assert.Null(folder.ParentId);
        Assert.Equal(0, folder.Order);
        Assert.Equal(experience, folder.Settings.Experience); // Not shown in the editor (M5): kept.
        Assert.Equal(gateway, folder.Settings.Gateway);
        Assert.Equal(SecuritySettings.Default with { AdminSession = true }, folder.Settings.Security);
        Assert.Null(folder.Settings.Display);
        Assert.Null(folder.Settings.Resources);
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "operator" }, folder.Settings.Credentials);
        Assert.Equal(3, app.Catalog.GetChildren(TestApp.Operations).Count); // The children are untouched.
        Assert.Equal(1, app.Store.SaveCount);
    }

    [Fact]
    public async Task ChildConnections_ResolveTheNewDefaults()
    {
        var app = TestApp.WithSample();
        var editor = Edit(app, TestApp.Operations);

        editor.Display.IsInherited = false;
        editor.Display.SizeMode = DisplaySizeMode.Fixed;
        editor.Display.WidthText = "1280";
        editor.Display.HeightText = "720";
        await editor.PrimaryCommand.ExecuteAsync(null);

        var db = app.Catalog.Resolve(TestApp.Db01);
        Assert.Equal(DisplaySizeMode.Fixed, db.Display.SizeMode);
        Assert.Equal(1280, db.Display.Width);
        Assert.Equal(720, db.Display.Height);
        Assert.Equal(SettingOrigin.Folder(TestApp.Operations, "운영"), db.Origins[SettingsGroup.Display]);

        // Outside the folder nothing changes.
        Assert.Equal(DisplaySettings.Default, app.Catalog.Resolve(TestApp.JumpHost).Display);
    }

    [Fact]
    public async Task Credentials_FolderProfile_IsWhatItsConnectionsResolve()
    {
        var app = ProfileSample.Create();
        var editor = Edit(app, TestApp.Development);

        editor.Credentials.Choice = CredentialChoice.Profile;
        editor.Credentials.SelectedProfile = editor.Credentials.Profiles.Single(profile => profile.Id == ProfileSample.Dev);
        await editor.PrimaryCommand.ExecuteAsync(null);

        var build = app.Catalog.Resolve(TestApp.Build01);
        Assert.Equal(CredentialMode.Direct, build.Credentials.Mode);
        Assert.Equal("dev", build.Credentials.UserName);
        Assert.Equal(ProfileSample.Dev, build.CredentialProfileId);
        Assert.Equal(SettingOrigin.Folder(TestApp.Development, "개발"), build.Origins[SettingsGroup.Credentials]);

        // A connection editor in that folder shows where the credentials come from.
        var child = app.CreateEditor();
        child.InitializeEdit(TestApp.Build01);
        Assert.Equal(string.Format(Strings.Editor_SummaryProfile, "개발 계정"), child.Credentials.InheritedSummary);
        Assert.Equal(string.Format(Strings.Editor_OriginFolder, "개발"), child.Credentials.InheritedOrigin);
    }

    [Fact]
    public async Task Save_NameEmpty_ShowsTheErrorOnTheBasicSection()
    {
        var app = TestApp.WithSample();
        var editor = Edit(app, TestApp.Lab);
        editor.SelectedSection = FolderEditorSection.Security;

        editor.Name = "   ";
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(FolderEditorSection.Basic, editor.SelectedSection);
        Assert.Equal(Strings.Validation_NameRequired, editor.GetFirstError(nameof(FolderEditorViewModel.Name)));
        Assert.Equal(0, app.Store.SaveCount);
    }

    [Fact]
    public async Task Save_ProfileWithoutSelection_ShowsTheCredentialsSection()
    {
        var app = TestApp.WithSample();
        var editor = Edit(app, TestApp.Lab);

        editor.Credentials.Choice = CredentialChoice.Profile;
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(FolderEditorSection.Credentials, editor.SelectedSection);
        Assert.Equal(Strings.Validation_ProfileRequired, editor.Credentials.GetFirstError(nameof(CredentialsSectionViewModel.SelectedProfile)));
    }

    [Fact]
    public async Task Save_FixedSizeOutOfRange_ShowsTheDisplaySection()
    {
        var app = TestApp.WithSample();
        var editor = Edit(app, TestApp.Operations);

        editor.Display.IsInherited = false;
        editor.Display.SizeMode = DisplaySizeMode.Fixed;
        editor.Display.WidthText = "100";
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(FolderEditorSection.Display, editor.SelectedSection);
        Assert.Equal(
            string.Format(Strings.Validation_ResolutionRange, 200, 8192),
            editor.Display.GetFirstError(nameof(DisplaySectionViewModel.WidthText)));
    }

    [Fact]
    public void IsDirty_SetByEdits_NotByLoading()
    {
        var editor = Edit(TestApp.WithSample(), TestApp.Development);
        Assert.False(editor.IsDirty);

        editor.Resources.IsInherited = false;

        Assert.True(editor.IsDirty);
    }

    [Fact]
    public void OnClosed_DropsTheTypedPassword()
    {
        var editor = Edit(TestApp.WithSample(), TestApp.Lab);
        editor.Credentials.Choice = CredentialChoice.Direct;
        editor.Credentials.Password = DummySecrets.Password;

        editor.OnClosed();

        Assert.Equal(string.Empty, editor.Credentials.Password);
    }

    [Fact]
    public void Save_ReadOnlyCatalog_IsDisabled()
    {
        var protector = new FakeCredentialProtector();
        var app = new TestApp(TestApp.SampleDocument(protector));
        var editor = Edit(app, TestApp.Lab);
        Assert.True(editor.PrimaryCommand.CanExecute(null));

        var readOnly = new TestApp(loadFailure: new Core.Abstractions.DataStoreException("broken"));
        readOnly.Catalog.AddFolder("only", null);
        var other = readOnly.CreateFolderEditor();
        other.InitializeEdit(readOnly.Catalog.GetChildren(null)[0].Id);

        Assert.False(other.PrimaryCommand.CanExecute(null));
    }

    [Fact]
    public void InitializeEdit_NotAFolder_Throws()
    {
        var app = TestApp.WithSample();

        Assert.Throws<ArgumentException>(() => app.CreateFolderEditor().InitializeEdit(TestApp.Web01));
        Assert.Throws<ArgumentException>(() => app.CreateFolderEditor().InitializeEdit(Guid.NewGuid()));
    }
}
