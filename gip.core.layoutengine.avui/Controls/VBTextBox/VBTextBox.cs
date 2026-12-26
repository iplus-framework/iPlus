using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Labs.Input;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit;
using gip.core.datamodel;
using gip.core.layoutengine.avui.Helperclasses;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia.Threading;

namespace gip.core.layoutengine.avui
{
    /// <summary>
    /// Represents a control that can be used to display or edit unformatted text.
    /// </summary>
    /// <summary xml:lang="de">
    /// Stellt ein Steuerelement dar, mit dem unformatierter Text angezeigt oder bearbeitet werden kann.
    /// </summary>
    [ACClassInfo(Const.PackName_VarioSystem, "en{'VBTextBox'}de{'VBTextBox'}", Global.ACKinds.TACVBControl, Global.ACStorableTypes.Required, true, false)]
    public class VBTextBox : MaskedTextBox, IVBContent, IACMenuBuilderWPFTree, IACObject, IClearVBContent, IVBContentReInitializable
    {
        private IACBSO _LastKnownBSOACComponent = null;
        private INotifyPropertyChanged _contextPropertyChangedSource;
        private string _rootBindingSegment;
        private bool _isRootRebindQueued;
        private object _lastObservedRootValue;

        private static string ExtractRootBindingSegment(string vbContent)
        {
            if (string.IsNullOrEmpty(vbContent))
                return null;

            int delimiterPos = vbContent.IndexOf('\\');
            if (delimiterPos < 0)
                return vbContent;
            if (delimiterPos == 0)
                return null;

            return vbContent.Substring(0, delimiterPos);
        }

        private object GetCurrentRootValue()
        {
            if (ContextACObject == null || string.IsNullOrEmpty(_rootBindingSegment))
                return null;

            try
            {
                return ContextACObject.ACUrlCommand(_rootBindingSegment);
            }
            catch
            {
                return null;
            }
        }

        private void EnsureContextChangeTracking()
        {
            string rootSegment = ExtractRootBindingSegment(VBContent);
            if (string.IsNullOrEmpty(rootSegment))
            {
                DetachContextChangeTracking();
                return;
            }

            var currentContext = ContextACObject as INotifyPropertyChanged;
            if (currentContext == null)
            {
                DetachContextChangeTracking();
                return;
            }

            if (ReferenceEquals(_contextPropertyChangedSource, currentContext)
                && string.Equals(_rootBindingSegment, rootSegment, StringComparison.Ordinal))
            {
                return;
            }

            DetachContextChangeTracking();
            _contextPropertyChangedSource = currentContext;
            _rootBindingSegment = rootSegment;
            _isRootRebindQueued = false;
            _lastObservedRootValue = GetCurrentRootValue();
            _contextPropertyChangedSource.PropertyChanged += ContextRoot_PropertyChanged;
        }

        private void DetachContextChangeTracking()
        {
            if (_contextPropertyChangedSource != null)
                _contextPropertyChangedSource.PropertyChanged -= ContextRoot_PropertyChanged;

            _contextPropertyChangedSource = null;
            _rootBindingSegment = null;
            _isRootRebindQueued = false;
            _lastObservedRootValue = null;
        }

        private void ContextRoot_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => ContextRoot_PropertyChanged(sender, e), DispatcherPriority.Normal);
                return;
            }

            if (!_Initialized || string.IsNullOrEmpty(_rootBindingSegment))
                return;

            if (!string.IsNullOrEmpty(e.PropertyName)
                && !string.Equals(e.PropertyName, _rootBindingSegment, StringComparison.Ordinal))
            {
                return;
            }

            var currentRootValue = GetCurrentRootValue();
            if (ReferenceEquals(_lastObservedRootValue, currentRootValue))
                return;

            _lastObservedRootValue = currentRootValue;

            if (_isRootRebindQueued)
                return;

            _isRootRebindQueued = true;

            void RebindAction()
            {
                _isRootRebindQueued = false;

                if (!IsLoaded)
                    return;

                _Initialized = false;
                InitVBControl();
            }

            Dispatcher.UIThread.Post(RebindAction, DispatcherPriority.Normal);
        }

        #region c'tors
        static VBTextBox()
        {
            StringFormatProperty = ContentPropertyHandler.StringFormatProperty.AddOwner<VBTextBox>();
        }

        public VBTextBox() : base()
        {
            this.Focusable = true;
            AddHandler(InputElement.ContextRequestedEvent, OnContextRequested, RoutingStrategies.Bubble);
        }

        /// <summary>
        /// Override StyleKeyOverride to use VBTextBox's own ControlTheme instead of TextBox's theme
        /// </summary>
        protected override Type StyleKeyOverride => typeof(VBTextBox);

        /// <summary>
        /// The event hander for Initialized event.
        /// </summary>
        protected override void OnInitialized()
        {
            base.OnInitialized();
            CmdBindingPaste = new CommandBinding();
            CmdBindingPaste.Command = ApplicationCommands.Paste;
            CmdBindingPaste.Executed += TextBox_Paste;
            CmdBindingCut = new CommandBinding();
            CmdBindingCut.Command = ApplicationCommands.Cut;
            CmdBindingCut.CanExecute += TextBox_CanCut;
            CommandManager.SetCommandBindings(this, new List<CommandBinding> { CmdBindingPaste, CmdBindingCut });
        }

        /// <summary>
        /// Overides the OnApplyTemplate method and run VBControl initialization.
        /// </summary>
        protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
        {
            base.OnApplyTemplate(e);
            InitVBControl();
        }

        #endregion

        #region Loaded-Event
        private CommandBinding CmdBindingPaste;
        private CommandBinding CmdBindingCut;

        /// <summary>
        /// Determines is control initialized or not.
        /// </summary>
        protected bool _Initialized = false;
        /// <summary>
        /// Initializes the VB control.
        /// </summary>
        protected virtual void InitVBControl()
        {
            if (_Initialized || DataContext == null)
                return;

            //EnsureContextChangeTracking();

            if (DisableContextMenu)
                ContextFlyout = null;

            _Initialized = true;
            BindingBase binding = null;
            if (String.IsNullOrEmpty(VBContent))
            {
                if (!string.IsNullOrEmpty(ACCaption) && ContextACObject != null)
                {
                    //ACCaptionTrans = this.Root().Environment.TranslateText(ContextACObject, ACCaption);
                    ACCaptionTrans = Translator.GetTranslation(ACIdentifier, ACCaption, this.Root().Environment.VBLanguageCode);
                }
                UpdateControlMode();
                return;
            }
            else if (ContextACObject == null)
            {
                binding = new Binding
                {
                    Path = VBContent,
                    UpdateSourceTrigger = TransferOnLostFocus ? UpdateSourceTrigger.LostFocus : UpdateSourceTrigger.Default
                };
                this.Bind(TextBox.TextProperty, binding);
                UpdateControlMode();
                return;
            }

            IACType dcACTypeInfo = null;
            object dcSource = null;
            string dcPath = "";
            Global.ControlModes dcRightControlMode = Global.ControlModes.Hidden;

            if (!ContextACObject.ACUrlBinding(VBContent, ref dcACTypeInfo, ref dcSource, ref dcPath, ref dcRightControlMode))
            {
                this.Root().Messages.LogDebug("Error00003", "VBTextBox", VBContent);
                return;
            }

            ProxyACRefConverter refConverter = ProxyACRefConverter.IfACRefGenerateConverter(out var tempBinding, ref dcACTypeInfo, ref dcPath, ref dcSource, ref dcRightControlMode);
            binding = tempBinding;

            _VBContentPropertyInfo = dcACTypeInfo;
            if (VBContentPropertyInfo == null)
            {
                this.Root().Messages.LogDebug("Error00003", "VBTextBox", String.Format("VBContent {0} is not  property",VBContent));
                return;
            }

            // Check if RightControlMode is locally set
            if (   !this.IsSet(VBTextBox.RightControlModeProperty)
                || RightControlMode < dcRightControlMode)
            {
                RightControlMode = dcRightControlMode;
            }

            bool isNumericValueBound = false;
            if (dcACTypeInfo != null)
                isNumericValueBound = TypeAnalyser.IsNumericType(dcACTypeInfo.ObjectType);

            // Check if TextAlignment is locally set
            if (isNumericValueBound && !this.IsSet(TextBox.TextAlignmentProperty))
                TextAlignment = TextAlignment.Right;

            // VBContent muß im XAML gestettet sein
            System.Diagnostics.Debug.Assert(VBContent != "");

            IsNullable = VBContentPropertyInfo.IsNullable;
            if (!string.IsNullOrEmpty(VBContentPropertyInfo.InputMask))
            {
                Mask = VBContentPropertyInfo.InputMask;
            }
            if (VBContentPropertyInfo.MaxLength.HasValue && VBContentPropertyInfo.MaxLength.Value > 0)
            {
                MaxLength = VBContentPropertyInfo.MaxLength.Value;
            }
            if (string.IsNullOrEmpty(ACCaption))
                ACCaptionTrans = VBContentPropertyInfo.ACCaption;
            else
                ACCaptionTrans = this.Root().Environment.TranslateText(ContextACObject, ACCaption);

            if (refConverter == null)
            {
                var concreteBinding = new Binding
                {
                    Source = dcSource,
                    Path = dcPath,
                    Mode = VBContentPropertyInfo.IsInput ? BindingMode.TwoWay : BindingMode.OneWay,
                    UpdateSourceTrigger = TransferOnLostFocus ? UpdateSourceTrigger.LostFocus : UpdateSourceTrigger.Default
                };
                
                if (!String.IsNullOrEmpty(VBValidation))
                    _ValidationRule = new VBValidationRule(null, true, ContextACObject, VBContent, VBValidation);

                if (!String.IsNullOrEmpty(StringFormat))
                    concreteBinding.StringFormat = StringFormat;
                
                binding = concreteBinding;
            }
            else
                isNumericValueBound = false;

            this.Bind(TextBox.TextProperty, binding);

            if (BSOACComponent != null)
            {
                var initStateBinding = new Binding
                {
                    Source = BSOACComponent,
                    Path = Const.InitState,
                    Mode = BindingMode.OneWay
                };
                this.Bind(VBTextBox.ACCompInitStateProperty, initStateBinding);
            }

            if (ContextACObject != null && ContextACObject is IACComponent)
            {
                var urlCmdBinding = new Binding
                {
                    Source = ContextACObject,
                    Path = Const.ACUrlCmdMessage,
                    Mode = BindingMode.OneWay
                };
                this.Bind(VBTextBox.ACUrlCmdMessageProperty, urlCmdBinding);
            }

            // DAMIR TEST
            if (ResourceKeyTestOn)
            {
                IEnumerable<object> resources = VBResourceFinder.FindResources(this);
                if (resources != null)
                {
                    foreach (object resource in resources)
                    {
                        if (resource is Style)
                        {
                            Style styleFromDictionary = resource as Style;
                            if (styleFromDictionary.Setters != null)
                            {
                                foreach (var setter in styleFromDictionary.Setters)
                                {
                                    if (setter is Setter)
                                    {
                                        var s = setter as Setter;
                                        if (s.Value is BindingBase)
                                            this.Bind(s.Property, s.Value as BindingBase);
                                        else
                                            SetValue(s.Property, s.Value);
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // Set tooltip if needed
            string tooltip = ToolTip.GetTip(this) as string;
            //if (!this.IsSet(TextBox.TextAlignmentProperty))
            if (!String.IsNullOrEmpty(tooltip))
            {
                ToolTip.SetTip(this, this.Root().Environment.TranslateText(ContextACObject, tooltip));
            }
            if (isNumericValueBound && !String.IsNullOrEmpty(this.StringFormat))
            {
                var tooltipBinding = new Binding
                {
                    Source = dcSource,
                    Path = dcPath,
                    Mode = BindingMode.OneWay
                };
                this.Bind(ToolTip.TipProperty, tooltipBinding);
            }

            if (AutoFocus)
            {
                try
                {
                    Focus();
                }
                catch (Exception e)
                {
                    string msg = e.Message;
                    if (e.InnerException != null && e.InnerException.Message != null)
                        msg += " Inner:" + e.InnerException.Message;

                    if (datamodel.Database.Root != null && datamodel.Database.Root.Messages != null && datamodel.Database.Root.InitState == ACInitState.Initialized)
                        datamodel.Database.Root.Messages.LogException("VBTextBox", "InitVBControl", msg);
                }
            }
        }

        bool _Loaded = false;
        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);
            InitVBControl();
            if (_Loaded)
                return;

            if (BSOACComponent != null && !String.IsNullOrEmpty(VBContent))
            {
                var bindingexp = BindingOperations.GetBindingExpressionBase(this, TextBox.TextProperty);
                if (bindingexp != null)
                {
                    IACObject boundToObject = bindingexp.GetSource() as IACObject;
                    try
                    {
                        if (boundToObject != null)
                            BSOACComponent.AddWPFRef(this.GetHashCode(), boundToObject);
                    }
                    catch (Exception exw)
                    {
                        this.Root().Messages.LogDebug("VBTextBox", "AddWPFRef", exw.Message);
                    }
                }
            }
            _Loaded = true;
        }

        protected override void OnUnloaded(RoutedEventArgs e)
        {
            base.OnUnloaded(e);
            if (!_Loaded)
                return;

            if (BSOACComponent != null && !String.IsNullOrEmpty(VBContent))
                (BSOACComponent ?? _LastKnownBSOACComponent)?.RemoveWPFRef(this.GetHashCode());

            _Loaded = false;
        }


        /// <summary>
        /// DeInitVBControl is used to remove all References which a WPF-Control refers to.
        /// It's needed that the Garbage-Collerctor can delete the object when it's removed from the Logical-Tree.
        /// Controls that implement this interface should bind itself to the InitState of the BSOACComponent.
        /// When the BSOACComponent stops and the property changes to Destructed- or DisposedToPool-State than this method should be called.
        /// </summary>
        /// <param name="bso">The bound BSOACComponent</param>
        public virtual void DeInitVBControl(IACComponent bso)
        {
            if (!_Initialized)
                return;
            _Initialized = false;
            DetachContextChangeTracking();
            if (bso != null && bso is IACBSO)
                (bso as IACBSO).RemoveWPFRef(this.GetHashCode());

            // TODO:
            //this.CommandBindings.Remove(CmdBindingPaste); //handle paste
            //this.CommandBindings.Remove(CmdBindingCut); //surpress cut

            _VBContentPropertyInfo = null;

            _ValidationRule = null;
            this.ClearAllBindings();
            _LastKnownBSOACComponent = null;
        }

        /// <summary>
        /// Forces a re-resolution of the VBContent-Binding against the current
        /// DataContext. Used by shared tooltip content, which must re-bind to the
        /// currently hovered item each time a tooltip opens.
        /// </summary>
        public void ReInitVBContent()
        {
            if (!_Initialized || String.IsNullOrEmpty(VBContent))
                return;
            _Initialized = false;
            InitVBControl();
        }

        /// <summary>
        /// Calls on when initialization state is changed.
        /// </summary>
        protected void InitStateChanged()
        {
            IACBSO bso = BSOACComponent ?? _LastKnownBSOACComponent;
            if (bso != null &&
                (ACCompInitState == ACInitState.Destructed || ACCompInitState == ACInitState.DisposedToPool))
                DeInitVBControl(bso ?? _LastKnownBSOACComponent);
        }
        #endregion

        #region Additional Dependency Properties

        #region ControlMode
        /// <summary>
        /// Represents the dependency property for control mode.
        /// </summary>
        public static readonly StyledProperty<Global.ControlModes> ControlModeProperty =
            AvaloniaProperty.Register<VBTextBox, Global.ControlModes>(nameof(ControlMode));

        /// <summary>
        /// Gets or sets the Control mode.
        /// </summary>
        public Global.ControlModes ControlMode
        {
            get { return GetValue(ControlModeProperty); }
            set 
            { 
                SetValue(ControlModeProperty, value);
            }
        }
        #endregion

        #region IsValueNull
        public static readonly StyledProperty<bool> IsValueNullProperty =
            AvaloniaProperty.Register<VBTextBox, bool>(nameof(IsValueNull), false);
        [Category("VBControl")]
        public bool IsValueNull
        {
            get { return GetValue(IsValueNullProperty); }
            set { SetValue(IsValueNullProperty, value); }
        }
        #endregion

        #region Layout

        /// <summary>
        /// Represents the dependency property for WidthCaption.
        /// </summary>
        public static readonly StyledProperty<GridLength> WidthCaptionProperty =
            AvaloniaProperty.Register<VBTextBox, GridLength>(nameof(WidthCaption), new GridLength(15, GridUnitType.Star));
        /// <summary>
        /// Gets or sets the width of caption.
        /// </summary>
        /// <summary xml:lang="de">
        /// Liest oder setzt die Breite der Beschriftung.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public GridLength WidthCaption
        {
            get { return GetValue(WidthCaptionProperty); }
            set { SetValue(WidthCaptionProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for WidthCaptionMax.
        /// </summary>
        public static readonly StyledProperty<double> WidthCaptionMaxProperty =
            AvaloniaProperty.Register<VBTextBox, double>(nameof(WidthCaptionMax), 150.0);
        /// <summary>
        /// Gets or sets the maximum width of caption.
        /// </summary>
        /// <summary xml:lang="de">
        /// Liest oder setzt die maximale Breite der Beschriftung.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public double WidthCaptionMax
        {
            get { return GetValue(WidthCaptionMaxProperty); }
            set { SetValue(WidthCaptionMaxProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for WidthContent.
        /// </summary>
        public static readonly StyledProperty<GridLength> WidthContentProperty =
            AvaloniaProperty.Register<VBTextBox, GridLength>(nameof(WidthContent), new GridLength(20, GridUnitType.Star));
        /// <summary>
        /// Gets or sets the width of content.
        /// </summary>
        /// <summary xml:lang="de">
        /// Liest oder setzt die maximale Breite der Beschriftung.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public GridLength WidthContent
        {
            get { return GetValue(WidthContentProperty); }
            set { SetValue(WidthContentProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for WidthContentMax.
        /// </summary>
        public static readonly StyledProperty<double> WidthContentMaxProperty =
            AvaloniaProperty.Register<VBTextBox, double>(nameof(WidthContentMax), Double.PositiveInfinity);
        /// <summary>
        /// Gets or sets the maximum width of content.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public double WidthContentMax
        {
            get { return GetValue(WidthContentMaxProperty); }
            set { SetValue(WidthContentMaxProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for WidthPadding.
        /// </summary>
        public static readonly StyledProperty<GridLength> WidthPaddingProperty =
            AvaloniaProperty.Register<VBTextBox, GridLength>(nameof(WidthPadding), new GridLength(0));
        /// <summary>
        /// Gets or sets the width of padding.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public GridLength WidthPadding
        {
            get { return GetValue(WidthPaddingProperty); }
            set { SetValue(WidthPaddingProperty, value); }
        }

        public static readonly StyledProperty<TextAlignment> TextAlignmentCaptionProperty =
            AvaloniaProperty.Register<VBTextBox, TextAlignment>(nameof(TextAlignmentCaption), TextAlignment.Left);
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public TextAlignment TextAlignmentCaption
        {
            get { return GetValue(TextAlignmentCaptionProperty); }
            set { SetValue(TextAlignmentCaptionProperty, value); }
        }

        /// <summary>
        /// Border thickness applied to BgElement while the TextBox has focus.
        /// Default 2 (existing look). Hosts that already draw their own frame
        /// (e.g. VBDateTimePicker's spinner) set this to 1 so the inner control
        /// does not shrink when it gains focus.
        /// </summary>
        public static readonly StyledProperty<Thickness> FocusBorderThicknessProperty =
            AvaloniaProperty.Register<VBTextBox, Thickness>(nameof(FocusBorderThickness), new Thickness(2d));
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public Thickness FocusBorderThickness
        {
            get { return GetValue(FocusBorderThicknessProperty); }
            set { SetValue(FocusBorderThicknessProperty, value); }
        }
        #endregion

        #region TransferOnLostFocus

        public static readonly StyledProperty<bool> TransferOnLostFocusProperty = 
            AvaloniaProperty.Register<VBTextBox, bool>(nameof(TransferOnLostFocus), true);
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public bool TransferOnLostFocus
        {
            get { return GetValue(TransferOnLostFocusProperty); }
            set { SetValue(TransferOnLostFocusProperty, value); }
        }


        /// <summary>
        /// Includes mask literals when formatted text is produced from the mask provider.
        /// </summary>
        public static readonly StyledProperty<bool> IncludeLiteralsProperty =
            AvaloniaProperty.Register<VBTextBox, bool>(nameof(IncludeLiterals), true);
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public bool IncludeLiterals
        {
            get { return GetValue(IncludeLiteralsProperty); }
            set { SetValue(IncludeLiteralsProperty, value); }
        }


        /// <summary>
        /// Represents the dependency property for IsSingleViewApp.
        /// </summary>
        public static readonly AttachedProperty<bool> IsSingleViewAppProperty =
            ContentPropertyHandler.IsSingleViewAppProperty.AddOwner<VBTextBox>();
        /// <summary>
        /// Determines if the application is a single view app.
        /// </summary>
        /// <summary xml:lang="de">
        /// Ermittelt, ob die Anwendung eine Single-View-App ist.
        /// </summary>
        [Category("VBControl")]
        [ACPropertyInfo(9999)]
        public bool IsSingleViewApp
        {
            get { return GetValue(IsSingleViewAppProperty); }
            set { SetValue(IsSingleViewAppProperty, value); }
        }

        #endregion //TransferOnLostFocus

        #region Mask
        /// <summary>
        /// Represents the dependency property for StringFormat.
        /// </summary>
        public static readonly AttachedProperty<string> StringFormatProperty;
        /// <summary>
        /// Gets or sets the string format for the control.
        /// </summary>
        /// <summary xml:lang="de">
        /// Liest oder setzt das Stringformat für das Steuerelement.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string StringFormat
        {
            get { return GetValue(StringFormatProperty); }
            set { SetValue(StringFormatProperty, value); }
        }

        #endregion

        #region Caption
        /// <summary>
        /// Represents the dependency property for ACCaption.
        /// </summary>
        public static readonly StyledProperty<string> ACCaptionProperty =
            AvaloniaProperty.Register<VBTextBox, string>(Const.ACCaptionPrefix);
        /// <summary>Translated Label/Description of this instance (depends on the current logon)</summary>
        /// <value>  Translated description</value>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string ACCaption
        {
            get { return GetValue(ACCaptionProperty); }
            set { SetValue(ACCaptionProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for ACCaptionTrans.
        /// </summary>
        public static readonly StyledProperty<string> ACCaptionTransProperty =
            AvaloniaProperty.Register<VBTextBox, string>(nameof(ACCaptionTrans));
        /// <summary>
        /// Gets or sets the ACCaption translation.
        /// </summary>
        /// <summary xml:lang="de">
        /// Liest oder setzt die ACCaption-Übersetzung.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string ACCaptionTrans
        {
            get { return GetValue(ACCaptionTransProperty); }
            set { SetValue(ACCaptionTransProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for ShowCaption.
        /// </summary>
        public static readonly StyledProperty<bool> ShowCaptionProperty =
            AvaloniaProperty.Register<VBTextBox, bool>(nameof(ShowCaption), true);
        /// <summary>
        /// Determines is control caption shown or not.
        /// </summary>
        /// <summary xml:lang="de">
        /// Legt fest, ob die Steuertitel angezeigt werden oder nicht.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public bool ShowCaption
        {
            get { return GetValue(ShowCaptionProperty); }
            set { SetValue(ShowCaptionProperty, value); }
        }

        public static readonly StyledProperty<bool> IsNullableProperty =
            AvaloniaProperty.Register<VBTextBox, bool>(nameof(IsNullable), false);
        [Category("VBControl")]
        public bool IsNullable
        {
            get { return GetValue(IsNullableProperty); }
            set { SetValue(IsNullableProperty, value); }
        }

        #endregion

        // DAMIR ONLY TEST:
        public bool ResourceKeyTestOn
        {
            get;
            set;
        }

        ///////////////////////////////////////////////

        /// <summary>
        /// Represents the dependency property for ACUrlCmdMessage.
        /// </summary>
        public static readonly StyledProperty<ACUrlCmdMessage> ACUrlCmdMessageProperty =
            AvaloniaProperty.Register<VBTextBox, ACUrlCmdMessage>(nameof(ACUrlCmdMessage));

        /// <summary>
        /// Gets or sets the ACUrlCmdMessage.
        /// </summary>
        public ACUrlCmdMessage ACUrlCmdMessage
        {
            get { return GetValue(ACUrlCmdMessageProperty); }
            set { SetValue(ACUrlCmdMessageProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for ACCompInitState.
        /// </summary>
        public static readonly StyledProperty<ACInitState> ACCompInitStateProperty =
            AvaloniaProperty.Register<VBTextBox, ACInitState>(nameof(ACCompInitState));

        /// <summary>
        /// Gets or sets the ACCompInitState.
        /// </summary>
        public ACInitState ACCompInitState
        {
            get { return GetValue(ACCompInitStateProperty); }
            set { SetValue(ACCompInitStateProperty, value); }
        }

        private bool _isHandlingTextInput = false;
        protected override void OnTextInput(TextInputEventArgs e)
        {
            try
            {
                _isHandlingTextInput = true;
                base.OnTextInput(e);
            }
            finally
            {
                _isHandlingTextInput = false;
            }
            _isHandlingTextInput = true;
        }

        protected override void UpdateDataValidation(AvaloniaProperty property, BindingValueType state, Exception error)
        {

        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            VBTextBox thisControl = this;
            if (change.Property == ACCompInitStateProperty)
                thisControl.InitStateChanged();
            else if (change.Property == MaskProperty)
            {
                if (MaskProvider != null)
                    MaskProvider.IncludeLiterals = IncludeLiterals;
            }
            else if (change.Property == BSOACComponentProperty)
            {
                IACBSO newBso = change.NewValue as IACBSO;
                IACBSO oldBso = change.OldValue as IACBSO;
                if (newBso != null)
                    _LastKnownBSOACComponent = newBso;
                else if (oldBso != null)
                    _LastKnownBSOACComponent = oldBso;
                if (change.NewValue == null && change.OldValue != null && !String.IsNullOrEmpty(thisControl.VBContent))
                {
                    IACBSO bso = change.OldValue as IACBSO;
                    if (bso != null && (bso.InitState == ACInitState.Destructed || bso.InitState == ACInitState.DisposedToPool))
                        thisControl.DeInitVBControl(bso ?? thisControl._LastKnownBSOACComponent);
                }
            }
            else if (change.Property == ControlModeProperty)
            {
                if (String.IsNullOrEmpty(thisControl.VBContent) && thisControl.ContextACObject == null)
                    thisControl.UpdateControlMode();
            }
            else if (change.Property == ACUrlCmdMessageProperty)
            {
                thisControl.OnACUrlMessageReceived();
            }
            // else if (change.Property == StyledElement.DataContextProperty)
            // {
            //     EnsureContextChangeTracking();

            //     if (_Initialized && !string.IsNullOrEmpty(thisControl.VBContent))
            //     {
            //         _Initialized = false;
            //         InitVBControl();
            //     }
            // }
            else if (change.Property == StringFormatProperty)
            {
                // Note: Avalonia handles binding updates differently
                // This would need to be implemented differently in Avalonia
            }
            else if (change.Property == IncludeLiteralsProperty)
            {
                if (MaskProvider != null)
                    MaskProvider.IncludeLiterals = IncludeLiterals;
            }
            else if (change.Property == ACCaptionProperty)
            {
                if (ContextACObject != null)
                {
                    if (!_Initialized)
                        return;
                    ACCaptionTrans = this.Root().Environment.TranslateText(ContextACObject, ACCaption);
                }
            }
            else if (change.Property == TextProperty)
            {
                // From Target to Source
                if (_isHandlingTextInput)
                {
                    VBTextBox_TargetUpdated(change.Sender, change);
                }
                // From Source to Target
                else
                {
                    VBTextBox_SourceUpdated(change.Sender, change);
                }
                //change.NewValue
            }
        }

        /// <summary>
        /// Handles the ACUrl message when it is received.
        /// </summary>
        public void OnACUrlMessageReceived()
        {
            if (ACUrlCmdMessage != null
                && ACUrlCmdMessage.ACUrl == Const.CmdFocusAndSelectAll
                && !String.IsNullOrEmpty(this.VBContent)
                && !String.IsNullOrEmpty(ACUrlCmdMessage.TargetVBContent)
                && (this.VBContent == ACUrlCmdMessage.TargetVBContent
                   || this.VBContent.Contains(ACUrlCmdMessage.TargetVBContent)))
            {
                Focus();
                SelectAll();
            }
        }

        #endregion

        #region IVBContent Member
        /// <summary>Unique Identifier in a Parent-/Child-Relationship.</summary>
        /// <value>The Unique Identifier as string</value>
        public string ACIdentifier
        {
            get
            {
                return Name;
            }
            set
            {
                Name = value;
            }
        }

        /// <summary>
        /// Represents the dependency property for VBValidation.
        /// </summary>
        public static readonly AttachedProperty<string> VBValidationProperty = 
            ContentPropertyHandler.VBValidationProperty.AddOwner<VBTextBox>();
        /// <summary>
        /// Name of the VBValidation property.
        /// </summary>
        /// <summary xml:lang="de">
        /// Name der Eigenschaft VBValidation.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string VBValidation
        {
            get { return GetValue(VBValidationProperty); }
            set { SetValue(VBValidationProperty, value); }
        }
        private VBValidationRule _ValidationRule = null;

        /// <summary>
        /// Represents the dependency property for DisableContextMenu.
        /// </summary>
        public static readonly AttachedProperty<bool> DisableContextMenuProperty = 
            ContentPropertyHandler.DisableContextMenuProperty.AddOwner<VBTextBox>();
        /// <summary>
        /// Determines is context menu disabled or enabled.
        /// </summary>
        /// <summary xml:lang="de">
        /// Ermittelt ist das Kontextmenü deaktiviert oder aktiviert
        /// </summary>
        [Category("VBControl")]
        [ACPropertyInfo(9999)]
        public bool DisableContextMenu
        {
            get { return GetValue(DisableContextMenuProperty); }
            set { SetValue(DisableContextMenuProperty, value); }
        }


        private bool Visible
        {
            get
            {
                return IsVisible;
            }
            set
            {
                if (value)
                {
                    if (RightControlMode > Global.ControlModes.Hidden)
                    {
                        IsVisible = true;
                    }
                }
                else
                {
                    IsVisible = false;
                }
            }
        }

        /// <summary>
        /// Updates a control mode.
        /// </summary>
        public void UpdateControlMode()
        {
            if (AutoScrollToEnd)
                this.ScrollToEnd();
            IACComponent elementACComponent = ContextACObject as IACComponent;
            if (elementACComponent == null)
            {
                if (ControlMode == Global.ControlModes.Disabled)
                {
                    if (!IsReadOnly)
                        IsReadOnly = true;
                }
                else if (ControlMode == Global.ControlModes.Enabled)
                {
                    if (IsReadOnly)
                        IsReadOnly = false;
                }
                return;
            }
            Global.ControlModesInfo controlModeInfo = elementACComponent.GetControlModes(this);
            Global.ControlModes controlMode = controlModeInfo.Mode;
            if (controlMode != ControlMode)
                ControlMode = controlMode;

            if (controlMode >= Global.ControlModes.Enabled)
                this.IsTabStop = true;
            else
                this.IsTabStop = false;

            if (controlMode == Global.ControlModes.Collapsed)
            {
                if (!IsVisible)
                    IsVisible = false;
            }
            else if (controlMode == Global.ControlModes.Hidden)
            {
                if (IsVisible)
                    IsVisible = false;
            }
            else
            {
                if (!IsVisible)
                    IsVisible = true;
                if (controlMode == Global.ControlModes.Disabled)
                {
                    if (!IsReadOnly)
                        IsReadOnly = true;
                }
                else
                {
                    if (IsReadOnly)
                        IsReadOnly = false;
                }
            }

            RemoteCommandAdornerManager.Instance.VisualizeIfRemoteControlled(this, elementACComponent, false);
            IsValueNull = controlModeInfo.IsNull;
        }

        /// <summary>
        /// Enables or disables auto focus.
        /// </summary>
        /// <summary xml:lang="de">
        /// Aktiviert oder deaktiviert den Autofokus.
        /// </summary>
        [Category("VBControl")]
        public bool AutoFocus { get; set; }

        IACType _VBContentPropertyInfo = null;
        /// <summary>
        /// Gets the ACClassProperty which describes a bounded property by VBContent.
        /// </summary>
        public ACClassProperty VBContentPropertyInfo
        {
            get
            {
                return _VBContentPropertyInfo as ACClassProperty;
            }
        }

        /// <summary>
        /// Represents the dependency property for RightControlMode.
        /// </summary>
        public static readonly StyledProperty<Global.ControlModes> RightControlModeProperty =
            AvaloniaProperty.Register<VBTextBox, Global.ControlModes>(nameof(RightControlMode));

        /// <summary>
        /// Gets or sets the right control mode.
        /// </summary>
        /// <summary xml:lang="de">
        /// Liest oder setzt den richtigen Kontrollmodus.
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public Global.ControlModes RightControlMode
        {
            get { return GetValue(RightControlModeProperty); }
            set { SetValue(RightControlModeProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for ACCaptionTrans.
        /// </summary>
        public static readonly StyledProperty<string> DisabledModesProperty =
            AvaloniaProperty.Register<VBTextBox, string>(nameof(DisabledModes));
        /// <summary>
        /// Disables the control. XAML sample: DisabledModes="Disabled"
        /// </summary>
        /// <summary xml:lang="de">
        /// Deaktiviert die Steuerung. XAML-Probe: DisabledModes="Disabled"
        /// </summary>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string DisabledModes
        {
            get { return GetValue(DisabledModesProperty); }
            set { SetValue(DisabledModesProperty, value); }
        }

        public static readonly StyledProperty<bool> AutoScrollToEndProperty = 
            AvaloniaProperty.Register<VBTextBox, bool>(nameof(AutoScrollToEnd));
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public bool AutoScrollToEnd
        {
            get { return GetValue(AutoScrollToEndProperty); }
            set { SetValue(AutoScrollToEndProperty, value); }
        }
        #endregion


        #region IACInteractiveObject Member
        public static readonly StyledProperty<string> VBContentProperty =
            AvaloniaProperty.Register<VBTextBox, string>(nameof(VBContent));

        /// <summary>By setting a ACUrl in XAML, the Control resolves it by calling the IACObject.ACUrlBinding()-Method. 
        /// The ACUrlBinding()-Method returns a Source and a Path which the Control use to create a WPF-Binding to bind the right value and set the WPF-DataContext.
        /// ACUrl's can be either absolute or relative to the DataContext of the parent WPFControl (or the ContextACObject of the parent IACInteractiveObject)</summary>
        /// <value>Relative or absolute ACUrl</value>
        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string VBContent
        {
            get { return GetValue(VBContentProperty); }
            set { SetValue(VBContentProperty, value); }
        }

        /// <summary>
        /// ContextACObject is used by WPF-Controls and mostly it equals to the FrameworkElement.DataContext-Property.
        /// IACInteractiveObject-Childs in the logical WPF-tree resolves relative ACUrl's to this ContextACObject-Property.
        /// </summary>
        /// <value>The Data-Context as IACObject</value>
        public IACObject ContextACObject
        {
            get
            {
                return DataContext as IACObject;
            }
        }

        /// <summary>
        /// Represents the dependency property for BSOACComponent.
        /// </summary>
        public static readonly AttachedProperty<IACBSO> BSOACComponentProperty = ContentPropertyHandler.BSOACComponentProperty.AddOwner<VBTextBox>();
        /// <summary>
        /// Gets or sets the BSOACComponent.
        /// </summary>
        public IACBSO BSOACComponent
        {
            get { return GetValue(BSOACComponentProperty); }
            set { SetValue(BSOACComponentProperty, value); }
        }

        /// <summary>
        /// ACAction is called when one IACInteractiveObject (Source) wants to inform another IACInteractiveObject (Target) about an relevant interaction-event.
        /// </summary>
        /// <param name="actionArgs">Information about the type of interaction and the source</param>
        public void ACAction(ACActionArgs actionArgs)
        {
            switch (actionArgs.ElementAction)
            {
                case Global.ElementActionType.ACCommand:
                    var query = actionArgs.DropObject.ACContentList.Where(c => c is ACCommand);
                    if (query.Any())
                    {
                        ACCommand acCommand = query.First() as ACCommand;
                        ACUrlCommand(acCommand.GetACUrl(), null);
                    }
                    break;
            }
        }

        /// <summary>
        /// It's called at the Target-IACInteractiveObject to inform the Source-IACInteractiveObject that ACAction ist allowed to be invoked.
        /// </summary>
        /// <param name="actionArgs">Information about the type of interaction and the source</param>
        /// <returns><c>true</c> if ACAction can be invoked otherwise, <c>false</c>.</returns>
        public bool IsEnabledACAction(ACActionArgs actionArgs)
        {
            switch (actionArgs.ElementAction)
            {
                case Global.ElementActionType.ACCommand:
                    {
                        var query = actionArgs.DropObject.ACContentList.Where(c => c is ACCommand);
                        if (query.Any())
                        {
                            ACCommand acCommand = query.First() as ACCommand;
                            return this.ReflectIsEnabledACUrlCommand(acCommand.GetACUrl(), null);
                        }
                    }
                    break;
            }
            return false;
        }
        #endregion


        #region IACObject Member


        /// <summary>
        /// Metadata (iPlus-Type) of this instance. ATTENTION: IACType are EF-Objects. Therefore the access to Navigation-Properties must be secured using the QueryLock_1X000 of the Global Database-Context!
        /// </summary>
        /// <value>  iPlus-Type (EF-Object from ACClass*-Tables)</value>
        public IACType ACType
        {
            get
            {
                return this.ReflectACType();
            }
        }

        /// <summary>
        /// A "content list" contains references to the most important data that this instance primarily works with. It is primarily used to control the interaction between users, visual objects, and the data model in a generic way. For example, drag-and-drop or context menu operations. A "content list" can also be null.
        /// </summary>
        /// <value> A nullable list ob IACObjects.</value>
        public IEnumerable<IACObject> ACContentList
        {
            get
            {
                List<IACObject> acContentList = new List<IACObject>();
                ACValueItem acTypedValue = new ACValueItem("", this.Text, VBContentPropertyInfo);
                acContentList.Add(acTypedValue);

                if (!String.IsNullOrEmpty(VBContent))
                {
                    int pos1 = VBContent.LastIndexOf('\\');
                    if ((pos1 != -1) && (ContextACObject != null))
                    {
                        acContentList.Add(ContextACObject.ACUrlCommand(VBContent.Substring(0, pos1)) as IACObject);
                    }
                }

                return acContentList;
            }
        }

        /// <summary>
        /// The ACUrlCommand is a universal method that can be used to query the existence of an instance via a string (ACUrl) to:
        /// 1. get references to components,
        /// 2. query property values,
        /// 3. execute method calls,
        /// 4. start and stop Components,
        /// 5. and send messages to other components.
        /// </summary>
        /// <param name="acUrl">String that adresses a command</param>
        /// <param name="acParameter">Parameters if a method should be invoked</param>
        /// <returns>Result if a property was accessed or a method was invoked. Void-Methods returns null.</returns>
        public object ACUrlCommand(string acUrl, params object[] acParameter)
        {
            return this.ReflectACUrlCommand(acUrl, acParameter);
        }

        /// <summary>
        /// Determines is ACUrlCommand is enabled or disabled.
        /// </summary>
        /// <param name="acUrl">The acUrl of command.</param>
        /// <param name="acParameter">The command parameters.</param>
        ///<returns>Returns true if is ACUrlCommand is enabled, otherwise false.</returns>
        public bool IsEnabledACUrlCommand(string acUrl, params Object[] acParameter)
        {
            return this.ReflectIsEnabledACUrlCommand(acUrl, acParameter);
        }

        /// <summary>
        /// Returns the parent object
        /// </summary>
        /// <value>Reference to the parent object</value>
        public IACObject ParentACObject
        {
            get
            {
                return Parent as IACObject;
            }
        }
        #endregion


        #region IACMenuBuilder Member
        /// <summary>
        /// Gets the context menu.
        /// </summary>
        /// <param name="vbContent">The vbContent parameter.</param>
        /// <param name="vbControl">The vbControl parameter.</param>
        ///<returns>Returns the list of ACMenu items.</returns>
        public virtual ACMenuItemList GetMenu(string vbContent, string vbControl)
        {
            ACMenuItemList acMenuItemList = new ACMenuItemList();
            AppendMenu(vbContent, vbControl, ref acMenuItemList);
            return acMenuItemList;
        }

        /// <summary>
        /// Appends the context menu.
        /// </summary>
        /// <param name="vbContent">The vbContent parameter.</param>
        /// <param name="vbControl">The vbControl parameter.</param>
        ///<param name="acMenuItemList">The acMenuItemList parameter.</param>
        public virtual void AppendMenu(string vbContent, string vbControl, ref ACMenuItemList acMenuItemList)
        {
            VBLogicalTreeHelper.AppendMenu(this, vbContent, vbControl, ref acMenuItemList);
            this.GetDesignManagerMenu(VBContent, ref acMenuItemList);
        }
        #endregion


        #region Methods
        [ACMethodInteraction("", "en{'Cut'}de{'Ausschneiden'}", (short)MISort.Cut, false)]
        public new void Cut()
        {
            base.Cut();
        }

        public bool IsEnabledCut()
        {
            return !string.IsNullOrEmpty(this.SelectedText) && !this.IsReadOnly;
        }

        [ACMethodInteraction("", "en{'Copy'}de{'Kopieren'}", (short)MISort.Copy, false)]
        public new void Copy()
        {
            base.Copy();
        }

        public bool IsEnabledCopy()
        {
            return !string.IsNullOrEmpty(this.SelectedText);
        }

        [ACMethodInteraction("", "en{'Paste'}de{'Einfügen'}", (short)MISort.Paste, false)]
        public new void Paste()
        {
            base.Paste();
        }

        public bool IsEnabledPaste()
        {
            return CanPaste;
        }

        [ACMethodInteraction("", "en{'Undo'}de{'Rückgängig'}", (short)MISort.Undo, false)]
        public new void Undo()
        {
            base.Undo();
        }

        public bool IsEnabledUndo()
        {
            return this.CanUndo && !this.IsReadOnly;
        }

        [ACMethodInteraction("", "en{'Redo'}de{'Wiederholen'}", (short)MISort.Redo, false)]
        public new void Redo()
        {
            base.Redo();
        }

        public bool IsEnabledRedo()
        {
            return this.CanRedo && !this.IsReadOnly;
        }

        [ACMethodInteraction("", "en{'Select all'}de{'Alles auswählen'}", (short)MISort.SelectAll, false)]
        public new void SelectAll()
        {
            base.SelectAll();
        }

        [ACMethodInteraction("", "en{'Clear'}de{'Löschen'}", (short)MISort.Clear, false)]
        public new void Clear()
        {
            if (VBContentPropertyInfo == null && TemplatedParent is IClearVBContent)
            {
                (TemplatedParent as IClearVBContent).Clear();
                return;
            }

            if (VBContentPropertyInfo != null)
            {
                if (VBContentPropertyInfo.IsNullable)
                {
                    this.Text = null;
                    var b = BindingOperations.GetBindingExpressionBase(this, TextProperty);
                    if (b != null)
                        b.UpdateSource();
                    UpdateControlMode();
                }
                else
                {
                    Type type = VBContentPropertyInfo.ObjectType;
                    if (type != null && type.IsValueType && ExpressionParser.IsNumericType(type))
                        this.Text = "0";
                    else
                        base.Clear();
                    var b = BindingOperations.GetBindingExpressionBase(this, TextProperty);
                    if (b != null)
                        b.UpdateSource();
                    UpdateControlMode();
                }
            }
            else
            {
                base.Clear();
                UpdateControlMode();
            }
        }

        public bool IsEnabledClear()
        {
            return this.IsVisible;
        }
        #endregion


        #region Event-Handling and Mask-Handling

        protected override void OnGotFocus(FocusChangedEventArgs e)
        {
            //SelectAll();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(FocusChangedEventArgs e)
        {
            base.OnLostFocus(e);

            if (HidePromptOnLeave && MaskProvider != null)
            {
                SetCurrentValue(TextProperty, MaskProvider.ToString(!HidePromptOnLeave, IncludeLiterals));
            }
        }


        /// <summary>
        /// Handles the OnContextMenuOpening event.
        /// </summary>
        /// <param name="e">The event arguments.</param>
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (e.InitialPressMouseButton == MouseButton.Right)
            {
                if (DisableContextMenu)
                {
                    e.Handled = true;
                    return;
                }
                if (ContextACObject != null && BSOACComponent != null)
                {
                    Point point = e.GetPosition(this);
                    TryOpenContextMenu(point);
                    e.Handled = true;
                }
            }
            base.OnPointerReleased(e);
        }

        private void OnContextRequested(object sender, ContextRequestedEventArgs e)
        {
            if (e.Handled)
                return;

            if (DisableContextMenu)
            {
                e.Handled = true;
                return;
            }

            if (ContextACObject == null || BSOACComponent == null)
                return;

            Point point;
            if (!e.TryGetPosition(this, out point))
                point = new Point();

            TryOpenContextMenu(point);
            e.Handled = true;
        }

        private bool TryOpenContextMenu(Point point)
        {
            if (ContextMenu is VBContextMenu { IsOpen: true })
                return true;

            ACActionMenuArgs actionArgs = new ACActionMenuArgs(this, point.X, point.Y, Global.ElementActionType.ContextMenu);
            BSOACComponent.ACAction(actionArgs);
            if (actionArgs.ACMenuItemList == null || !actionArgs.ACMenuItemList.Any())
                return false;

            VBContextMenu vbContextMenu = new VBContextMenu(this, actionArgs.ACMenuItemList);
            ContextMenu = vbContextMenu;
            if (vbContextMenu.PlacementTarget == null)
                vbContextMenu.PlacementTarget = this;
            vbContextMenu.Closed += (s, args) =>
            {
                if (ReferenceEquals(ContextMenu, vbContextMenu))
                    ContextMenu = null;
            };
            ContextMenu.Open();
            return true;
        }

        //protected override void OnAccessKey(RoutedEventArgs e)
        //{
        //    base.OnAccessKey(e);
        //    this.Focus();
        //}

        void VBTextBox_SourceUpdated(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            UpdateControlMode();
        }

        void VBTextBox_TargetUpdated(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (_ValidationRule != null)
                _ValidationRule.Validate(this, e.NewValue, System.Globalization.CultureInfo.CurrentUICulture);
            UpdateControlMode();
        }

        private void UpdateText(MaskedTextProvider provider, int position)
        {
            if (provider == null)
                return;

            Text = provider.ToDisplayString();
            this.SelectionStart = position;
        }

        private async void TextBox_Paste(object sender, Avalonia.Labs.Input.ExecutedRoutedEventArgs e)
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard == null)
                return;

            string text = await clipboard.TryGetTextAsync();
            if (string.IsNullOrEmpty(text))
                return;

            text = text.Trim();
            if (string.IsNullOrEmpty(text))
                return;

            MaskedTextProvider provider = MaskProvider;
            if (provider != null)
            {
                int position = this.SelectionStart;
                provider.Set(text);
                UpdateText(provider, position);
            }
            else
            {
                if (string.IsNullOrEmpty(this.Text))
                {
                    this.Text = text;
                }
                else
                {
                    string pre = this.SelectionStart > 0 ? this.Text.Substring(0, this.SelectionStart) : "";
                    string post = this.Text.Substring(this.SelectionStart + (this.SelectionEnd - this.SelectionStart));
                    this.Text = pre + text + post;
                    this.SelectionStart = (pre + text).Length;
                    this.SelectionEnd = this.SelectionStart;
                }
            }
        }


        private void TextBox_CanCut(object sender, Avalonia.Labs.Input.CanExecuteRoutedEventArgs e)
        {
            MaskedTextProvider provider = MaskProvider;
            if (provider != null)
            {
                e.CanExecute = false;
                e.Handled = true;
            }
        }

        #endregion

        #region WPF-Design
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                var b = BindingOperations.GetBindingExpressionBase(this, TextProperty);
                if (b != null)
                {
                    b.UpdateSource();
                }
                SelectAll();
            }
            else if (e.Key == Key.Escape)
            {
                var b = BindingOperations.GetBindingExpressionBase(this, TextProperty);
                if (b != null)
                {
                    b.UpdateTarget();
                }
            }
            base.OnKeyDown(e);
        }

        #endregion

        #region IACObject Member

        /// <summary>
        /// Returns a ACUrl relatively to the passed object.
        /// If the passed object is null then the absolute path is returned
        /// </summary>
        /// <param name="rootACObject">Object for creating a realtive path to it</param>
        /// <returns>ACUrl as string</returns>
        public string GetACUrl(IACObject rootACObject = null)
        {
            return ACIdentifier;
        }

        /// <summary>
        /// Method that returns a source and path for WPF-Bindings by passing a ACUrl.
        /// </summary>
        /// <param name="acUrl">ACUrl of the Component, Property or Method</param>
        /// <param name="acTypeInfo">Reference to the iPlus-Type (ACClass)</param>
        /// <param name="source">The Source for WPF-Databinding</param>
        /// <param name="path">Relative path from the returned source for WPF-Databinding</param>
        /// <param name="rightControlMode">Information about access rights for the requested object</param>
        /// <returns><c>true</c> if binding could resolved for the passed ACUrl<c>false</c> otherwise</returns>
        public bool ACUrlBinding(string acUrl, ref IACType acTypeInfo, ref object source, ref string path, ref Global.ControlModes rightControlMode)
        {
            return false;
        }

        public bool ACUrlTypeInfo(string acUrl, ref ACUrlTypeInfo acUrlTypeInfo)
        {
            return this.ReflectACUrlTypeInfo(acUrl, ref acUrlTypeInfo);
        }

        #endregion
    }
}
