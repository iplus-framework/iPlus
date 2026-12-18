using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core.Plugins;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CoreWCF.IdentityModel.Tokens;
using gip.core.autocomponent;
using gip.core.datamodel;
using gip.core.wpfservices.avui;
using gip.core.layoutengine.avui;
using gip.ext.designer.avui.Controls;
using gip.iplus.client.avui.Views;
using Org.BouncyCastle.Bcpg.OpenPgp;
using ReactiveUI;
using ReactiveUI.Avalonia;
using Splat;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Text;

namespace gip.iplus.client.avui;

public partial class App : Application
{
    private const string SettingsFileName = "usersettings.json";

    static ACStartUpRoot _StartUpManager = null;
    public static App _GlobalApp = null;
    public static Func<IWPFServices> WpfServicesFactory { get; set; }
    public static Func<IEnumerable<IExternalLoginProvider>> ExternalLoginProvidersFactory { get; set; }
    // Optional hook (e.g. AutoLogout.Init of the desktop client) that is invoked on the UI thread
    // after the MainWindow was created and shown.
    public static Action AfterMainWindowShown { get; set; }
    private LoginWindow _LoginWindow = null;
    private LoginView _LoginView = null;
    private Settings _AppSettings = null;

    #region internal Delegates

    public static new App Current
    {
        get { return Application.Current as App; }
    }

    #endregion

    #region c'tors
    public App()
    {
        // Apply the regional format configured in the OS (also when the launcher/IDE did not export LANG/LC_*).
        OsCultureHelper.ApplyOsCulture();
        AppDomain.CurrentDomain.UnhandledException += new UnhandledExceptionEventHandler(CurrentDomain_UnhandledException);
    }
    #endregion

    #region Global Exception-Handler
    // Handle the UI exceptions by showing a dialog box, and asking the user whether
    // or not they wish to abort execution.
    // NOTE: This exception cannot be kept from terminating the application - it can only 
    // log the event, and inform the user about it. 
    private static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            Exception ex = (Exception)e.ExceptionObject;
            if (ACRoot.SRoot != null)
            {
                if (ACRoot.SRoot.Messages != null)
                {
                    StringBuilder desc = new StringBuilder();
                    StackTrace stackTrace = new StackTrace(ex, true);
                    for (int i = 0; i < stackTrace.FrameCount; i++)
                    {
                        StackFrame sf = stackTrace.GetFrame(i);
                        desc.AppendFormat(" Method: {0}", sf.GetMethod());
                        desc.AppendFormat(" File: {0}", sf.GetFileName());
                        desc.AppendFormat(" Line Number: {0}", sf.GetFileLineNumber());
                        desc.AppendLine();
                    }

                    ACRoot.SRoot.Messages.LogException("App.CurrentDomain_UnhandledException", "0", ex.Message);
                    if (ex.InnerException != null && !String.IsNullOrEmpty(ex.InnerException.Message))
                        ACRoot.SRoot.Messages.LogException("App.CurrentDomain_UnhandledException", "0", ex.InnerException.Message);

                    string stackDesc = desc.ToString();
                    ACRoot.SRoot.Messages.LogException("App.CurrentDomain_UnhandledException", "Stacktrace", stackDesc);
                }
            }
        }
        catch (Exception exc)
        {
            try
            {
                Msg userMsg = new Msg() { Message = "Fatal Non-UI Error. Could not write the error to the event log. Reason: " + exc.Message, MessageLevel = eMsgLevel.Info };
                VBWindowDialogMsg vbMessagebox = new VBWindowDialogMsg(userMsg, eMsgButton.OK, null);
                vbMessagebox.ShowMessageBox();
            }
            finally
            {
                if (ACRoot.SRoot != null)
                    _= ACRoot.SRoot.ACDeInit();
                // Ist notwendig, damit die Anwendung auch wirklich als Prozess beendet wird
                if (App._GlobalApp.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                    desktop.Shutdown();
            }
        }
    }
    #endregion

    #region Startup

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    // NOTE: There is deliberately no PumpingWaitHook registration here. Avalonia's browser
    // dispatcher (BrowserSingleThreadedDispatcherImpl) does not implement
    // IControlledDispatcherImpl, so Dispatcher.PushFrame throws PlatformNotSupportedException
    // on WASM and a nested pump is impossible. Synchronous remote invocations must use the
    // async path instead (ACComponent.ACActionAsync / ACObjectRMInvoker.ExecuteMethodAsync);
    // the sync InvokeRemote fails fast on the browser (see ACObjectRMInvoker).

    public override void OnFrameworkInitializationCompleted()
    {
        _GlobalApp = this;
        // Browser (WASM): single-threaded runtime — the same synchronous design-load
        // cascades that cause Android ANRs freeze the whole tab here. Opt in to
        // incremental design/VBVisual loading (deferred via Background-priority
        // dispatcher ticks) so input is processed between load steps.
        if (OperatingSystem.IsBrowser())
            gip.core.layoutengine.avui.VBDesign.IncrementalDesignLoading = true;
        // Browser (WASM): route client-local settings to localStorage before anything
        // reads CommandLineHelper.Settings or the App user settings.
        BrowserSettingsStorage.Register();
        IWPFServices wpfServices = WpfServicesFactory != null
            ? WpfServicesFactory()
            : new core.wpfservices.avui.WPFServices();
        _StartUpManager = new ACStartUpRoot(wpfServices);

        List<IExternalLoginProvider> externalLoginProviders;
        try
        {
            externalLoginProviders = (ExternalLoginProvidersFactory?.Invoke() ?? Enumerable.Empty<IExternalLoginProvider>()).ToList();
        }
        catch
        {
            externalLoginProviders = new List<IExternalLoginProvider>();
        }


        IClassicDesktopStyleApplicationLifetime desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

        

        if (desktop != null)
        {
            // AutoSuspendHelper subscribes to lifetime Exit and can block shutdown on Linux/X11.
            // Keep it opt-in via environment variable until the upstream issue is resolved.
            var enableAutoSuspend = string.Equals(
                System.Environment.GetEnvironmentVariable("IPLUS_ENABLE_AUTOSUSPEND"),
                "1",
                StringComparison.OrdinalIgnoreCase);

            if (enableAutoSuspend)
            {
                var suspension = new ReactiveUI.Avalonia.AutoSuspendHelper(ApplicationLifetime);
                ConfigureReactiveUISuspension();
                suspension.OnFrameworkInitializationCompleted();
            }
            else
            {
                _AppSettings = LoadSettingsFromDisk();
            }

            // Avoid duplicate validations from both Avalonia and the CommunityToolkit. 
            // More info: https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
            DisableAvaloniaDataAnnotationValidation();

            

            // Show splash screen window
            _LoginWindow = new LoginWindow(
                () =>
                {
                    _ = HandleLoginAndStartupAsync();
                },
                () =>
                {
                    ControlManager.RegisterImplicitStyles(this);

                    if (desktop != null)
                    {
                        desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
                        // If login was successful, show main window
                        if (ACRoot.SRoot != null)
                        {
                            var mainWindow = new MainWindow();
                                UpdateLicenseTitle(mainWindow);
                                desktop.MainWindow = mainWindow;
                                desktop.MainWindow.Show();

                                // A hook must never break the startup (e.g. AutoLogout.Init of the desktop client).
                                try { AfterMainWindowShown?.Invoke(); } catch { }
                        }
                        else
                        {
                            desktop.Shutdown();
                        }
                    }
                },
                externalLoginProviders
            );
            _LoginWindow.DataContext = _AppSettings;
            _LoginWindow.Show();
        }
        else
        {
            ISingleViewApplicationLifetime singleViewPlatform = ApplicationLifetime as ISingleViewApplicationLifetime;
            if (singleViewPlatform != null)
            {
                UserControl rootControl = new UserControl();

                // Avoid duplicate validations from both Avalonia and the CommunityToolkit. 
                // More info: https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
                DisableAvaloniaDataAnnotationValidation();

                _LoginView = new LoginView(
                () =>
                {
                    return HandleLoginAndStartupAsync();
                },
                () =>
                {
                    // Fast registrations run synchronously (~1 s). The expensive
                    // IPlusTheme instantiation (~3.5 s on Android) plus the view
                    // creation run in a separate dispatcher turn: pending input is
                    // dispatched between the turns (ANR prevention), and controls
                    // are still created only AFTER the theme is fully applied
                    // (controls created before their ControlTheme exists never
                    // re-template correctly).
                    ControlManager.RegisterImplicitStylesFast(this);
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        ControlManager.RegisterIPlusTheme(this);

                    if (singleViewPlatform != null)
                    {
                        // If login was successful, show main window
                        if (ACRoot.SRoot != null)
                        {
                            // Two root modes are available on single-view platforms (browser/
                            // Android), selected by the "MobileModeEnabled" checkbox in the
                            // login SettingsGrid (persisted via CommandLineHelper.Settings):
                            //   true  -> mobile "hamburger" mode: MainSingleView, business
                            //            objects load DUMainMobile designs (touch optimized)
                            //   false -> desktop mode: MainView with menu bar/docking, business
                            //            objects load DUMain designs (same as desktop client)
                            bool singleViewMode = true;
                            ACValueItem singleViewSetting = CommandLineHelper.Settings
                                .Where(c => c.ACCaptionTranslation == nameof(LoginView.MobileModeEnabled))
                                .FirstOrDefault();
                            if (singleViewSetting?.Value is bool b)
                                singleViewMode = b;

                            if (singleViewMode)
                            {
                                MainSingleView singleView = new MainSingleView();
                                singleView.DataContext = ACRoot.SRoot.Businessobjects;
                                ACRoot.SRoot.RootPageWPF = singleView;

                                rootControl.Content = singleView;
                            }
                            else
                            {
                                // Desktop mode on a single-view platform: behave exactly like
                                // the desktop client (e.g. do not skip the first NavSearch).
                                WPFServices.DesktopModeOverride = true;

                                MainView mainView = new MainView();
                                mainView.DataContext = ACRoot.SRoot.Businessobjects;
                                ACRoot.SRoot.RootPageWPF = mainView;

                                rootControl.Content = mainView;
                            }

                            // Assign to MainView
                            //singleViewPlatform.MainView = singleView;

                        }
                    }
                    }, Avalonia.Threading.DispatcherPriority.Normal);
                },
                externalLoginProviders
            );

                _AppSettings = new Settings();
                _LoginView.DataContext = _AppSettings;

                // Browser/Android clients have no ConnectionStrings.config: inject the
                // connection settings entered in the SettingsGrid when the user presses Login.
                // Skipped when the LoginView defers the apply (Entra device-code flow, or
                // Browser/WASM — the async core must not run via the blocking sync wrapper
                // on the single-threaded WASM runtime); the deferred path handles it.
                _LoginView.LoginStarted += (s, e) => { if (!LoginView.EntraApplyDeferred && !OperatingSystem.IsBrowser()) _LoginView.ApplyConnectionSettingsFromHelper(); };

                rootControl.Content = _LoginView;
                singleViewPlatform.MainView = rootControl;
            }
        }


        base.OnFrameworkInitializationCompleted();
    }

    private void ConfigureReactiveUISuspension()
    {
        var suspensionHost = Locator.Current.GetService<ISuspensionHost>();

        if (suspensionHost == null)
        {
            _AppSettings = LoadSettingsFromDisk();
            return;
        }

        suspensionHost.CreateNewAppState = () => new Settings();
        suspensionHost.SetupDefaultSuspendResume(new NewtonsoftJsonSuspensionDriver("appstate.json"));
        _AppSettings = suspensionHost.GetAppState<Settings>() ?? LoadSettingsFromDisk();
    }

    private Settings LoadSettingsFromDisk()
    {
        try
        {
            // Browser (WASM): no writable file system — load from localStorage instead.
            string browserJson = BrowserSettingsStorage.LoadAppSettingsJson();
            if (browserJson != null)
            {
                var browserSettings = Newtonsoft.Json.JsonConvert.DeserializeObject<Settings>(browserJson);
                return browserSettings ?? new Settings();
            }

            var path = GetSettingsFilePath();
            if (!File.Exists(path))
                return new Settings();

            var json = File.ReadAllText(path);
            var settings = Newtonsoft.Json.JsonConvert.DeserializeObject<Settings>(json);
            return settings ?? new Settings();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"App: failed to load settings file. {ex.GetType().Name}: {ex.Message}");
            return new Settings();
        }
    }

    private void SaveSettingsToDisk()
    {
        if (_AppSettings == null)
            return;

        try
        {
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(_AppSettings, Newtonsoft.Json.Formatting.Indented);
            // Browser (WASM): no writable file system — persist to localStorage instead.
            if (OperatingSystem.IsBrowser())
            {
                BrowserSettingsStorage.SaveAppSettingsJson(json);
                return;
            }
            var path = GetSettingsFilePath();
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"App: failed to save settings file. {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string GetSettingsFilePath()
    {
        var appData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
            appData = AppContext.BaseDirectory;

        var settingsDir = Path.Combine(appData, "gip.iplus.client.avui");
        Directory.CreateDirectory(settingsDir);
        return Path.Combine(settingsDir, SettingsFileName);
    }

    private void DisableAvaloniaDataAnnotationValidation()
    {
        // Avalonia 12 no longer exposes BindingPlugins publicly in this package variant.
        // Keep method for compatibility; validation plugin cleanup is skipped.
    }

    public void ShutdownApplication()
    {
        SaveSettingsToDisk();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Prefer graceful shutdown first; force-shutdown from a close callback can deadlock
            // in some X11/GLib cleanup paths.
            if (!desktop.TryShutdown())
            {
                desktop.Shutdown();
            }
        }
    }


    /// <summary>
    /// L�dt die VarioiplusLogin- und Window1-Klasse und stellt die Interaktionslogik
    /// f�r das UI der VarioiplusLogin-Klasse.
    /// </summary>
    /// <param name="varioiplusLogin">Eine Instanz der VarioiplusLogin-Klasse</param>
    /// <remarks>Wird in einer Instanz des ApplicationInitializeDelegate verarbeitet.</remarks>
    private async Task HandleLoginAndStartupAsync()
    {
        Console.WriteLine("App: HandleLoginAndStartup started");
        // Tunnel preparation for config-file-driven clients (docs §9.24): must run
        // BEFORE any Database static init (ACRoot.SRoot below) and on this background
        // thread (the Entra device-code poll blocks). No-op when the settings store
        // drives the connection (LoginView path) or no tunnel is configured.
        LoginView.PrepareTunnelConnectionFromConfig();
        // Browser/WASM has no real command line; GetCommandLineArgs may throw there.
        string[] cmLineArg = Array.Empty<string>();
        try
        {
            cmLineArg = System.Environment.GetCommandLineArgs() ?? Array.Empty<string>();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"App: command line args not available. {ex.GetType().Name}: {ex.Message}");
        }

        bool registerACObjects = false;
        bool propPersistenceOff = false;
        bool wcfOff = cmLineArg.Contains("/" + Const.StartupParamWCFOff);
        bool simulation = cmLineArg.Contains("/" + Const.StartupParamSimulation);
        bool fullscreen = cmLineArg.Contains("/" + Const.StartupParamFullscreen);

        Console.WriteLine("App: HandleLoginAndStartup: accessing ACRoot.SRoot (may init Database)..."); // TEMPORARY tracing
        if (ACRoot.SRoot != null)
            ACRoot.SRoot.Environment.License.PropertyChanged += License_PropertyChanged;
        Console.WriteLine("App: HandleLoginAndStartup: ACRoot.SRoot done."); // TEMPORARY tracing

        if (!cmLineArg.Contains("/autologin"))
        {
#if DEBUG
            if (string.IsNullOrEmpty(_AppSettings.UserName))
                _AppSettings.UserName = "superuser";
            if (string.IsNullOrEmpty(_AppSettings.Password))
                _AppSettings.Password = "superuser";
#endif
        }

        if (cmLineArg.Contains("-controlLoad=True"))
            _LoginWindow.IsLoginWithControlLoad = true;

        String errorMsg = "";
        for (int i = 0; i < 3; i++)
        {
            if (!cmLineArg.Contains("/autologin") || i > 0)
            {
                if (_LoginWindow != null)
                {
                    _LoginWindow.DisplayLogin(true, errorMsg);
                    _LoginWindow.WaitOnLoginResult();
                    errorMsg = "";
                    registerACObjects = _AppSettings.CtrlPressed;
                    _LoginWindow.DisplayLogin(false, errorMsg);
                }
                else if (_LoginView != null)
                {
                    Console.WriteLine($"App: HandleLoginAndStartup: attempt {i}, DisplayLogin + WaitOnLoginResult..."); // TEMPORARY tracing
                    _LoginView.DisplayLogin(true, errorMsg);
                    await _LoginView.WaitOnLoginResultAsync();
                    Console.WriteLine("App: HandleLoginAndStartup: WaitOnLoginResult completed."); // TEMPORARY tracing
                    errorMsg = "";
                    _LoginView.DisplayLogin(false, errorMsg);
                }
            }
            else
            {
                if (i > 0)
                    break;
                // TODO: Windows oder Linux automatic login
                //UserName = WindowsIdentity.GetCurrent().Name.Split('\\')[1];
                //PassWord = "autologin";
            }

            if (string.IsNullOrEmpty(_AppSettings.UserName) || string.IsNullOrEmpty(_AppSettings.Password))
                break;

            ControlManager.WpfTheme = _AppSettings.WPFTheme;
            Console.WriteLine($"App: LoginUser starting for user '{_AppSettings.UserName}' (attempt {i + 1})...");
            short result = _StartUpManager.LoginUser(_AppSettings.UserName, _AppSettings.Password, registerACObjects, propPersistenceOff, ref errorMsg, wcfOff, simulation, fullscreen);
            Console.WriteLine($"App: LoginUser returned {result}.");
            var postLoginStopwatch = System.Diagnostics.Stopwatch.StartNew();
            if (result == 1)
            {
                SaveSettingsToDisk();
                Console.WriteLine($"App: SaveSettingsToDisk took {postLoginStopwatch.ElapsedMilliseconds} ms");

                if (cmLineArg.Contains("/autologin"))
                {
                    var suspensionHost = Locator.Current.GetService<ISuspensionHost>();
                    if (suspensionHost != null)
                        suspensionHost.ShouldPersistState = Observable.Never<IDisposable>();
                }

                    break;
            }
            // No License
            if (result == -1)
                break;
        }
    }


    private void License_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e != null && (e.PropertyName == "IsTrial" || e.PropertyName == "IsOpenEdition"))
        {
            IClassicDesktopStyleApplicationLifetime desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
            if (desktop != null)
            {
                if (!Dispatcher.UIThread.CheckAccess())
                {
                    Dispatcher.UIThread.Post(() => UpdateLicenseTitle(desktop.MainWindow), DispatcherPriority.Send);
                }
                else
                    UpdateLicenseTitle(desktop.MainWindow);
            }
        }
    }

    private void UpdateLicenseTitle(Window mainWindow)
    {
        string info = "";
#if DEBUG
        info = "DEBUG";
#else
                if (ACRoot.SRoot.Environment.License.IsOpenEdition)
                    info = "Open Edition";
                else if (ACRoot.SRoot.Environment.License.IsDeveloper)
                    info = "Development";
                else if (ACRoot.SRoot.Environment.License.IsRemoteDeveloper)
                    info = "Remote development";
#endif

        mainWindow.Title = String.Format("iPlus{3}({0}, {1}) {2}", ACRoot.SRoot.Environment.User.VBUserName,
                                                                  ACRoot.SRoot.Environment.DatabaseName, info, ACRoot.SRoot.Environment.License.LicensedToTitle);
    }
    #endregion
}