using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.ComponentModel;
using gip.core.layoutengine.avui.Helperclasses;
using gip.core.datamodel;
using System.Transactions;
using System.Reflection;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia;
using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using gip.ext.designer.avui;
using Avalonia.Markup.Xaml.Templates;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Styling;
using static Avalonia.Controls.AutoCompleteBox;
using Microsoft.EntityFrameworkCore;

namespace gip.core.layoutengine.avui
{
    ///<summary>
    ///Control for displaying a value with list selection.
    ///</summary>
    /// <summary xml:lang="de">
    /// Steuerelement zur Darstellung von einem Wert mit Listenauswahl.
    /// </summary>
    [ACClassInfo(Const.PackName_VarioSystem, "en{'VBComboBox'}de{'VBComboBox'}", Global.ACKinds.TACVBControl, Global.ACStorableTypes.Required, true, false)]
    public class VBComboBox : ComboBox, IVBContent, IVBSource, IACMenuBuilderWPFTree, IACObject
    {
        private IACBSO _LastKnownBSOACComponent = null;
        // Pseudo classes for Avalonia to replace x:Null comparison
        public static readonly StyledProperty<bool> HasSelectedValueProperty =
            AvaloniaProperty.Register<VBComboBox, bool>(nameof(HasSelectedValue), false);

        /// <summary>
        /// Intermediate property for the TwoWay binding to the entity property (VBContent).
        /// The selection is never bound TwoWay directly: Avalonia's SelectingItemsControl resets
        /// SelectedItem to null whenever the pushed item is not (yet) contained in Items
        /// (e.g. while NavObjectList is refreshed after a DataGrid row change). With a direct
        /// TwoWay binding that spurious null would be written back into the entity and sever
        /// required EF relationships. Instead the entity binding targets this property and the
        /// value is forwarded to/from the selection only through guarded code paths
        /// (see WriteSelectionToSource and the SelectedItemSource handling in OnPropertyChanged).
        /// </summary>
        public static readonly StyledProperty<object> SelectedItemSourceProperty =
            AvaloniaProperty.Register<VBComboBox, object>(nameof(SelectedItemSource));

        public object SelectedItemSource
        {
            get { return GetValue(SelectedItemSourceProperty); }
            set { SetValue(SelectedItemSourceProperty, value); }
        }

        public bool HasSelectedValue
        {
            get { return GetValue(HasSelectedValueProperty); }
            private set { SetValue(HasSelectedValueProperty, value); }
        }

        // Define pseudo classes - using string-based pseudo classes for Avalonia
        private const string HasValuePseudoClass = ":has-value";
        private const string NoValuePseudoClass = ":no-value";

        static VBComboBox()
        {
            // Add class handler to intercept text input even when handled by TextBox
            InputElement.TextInputEvent.AddClassHandler<VBComboBox>(
                (cb, e) => cb.HandleTextInputForSearch(e),
                RoutingStrategies.Bubble,
                handledEventsToo: true);
        }

        public VBComboBox()
        {
            VisibilityFilterRow = false;
            AddHandler(InputElement.ContextRequestedEvent, OnContextRequested, RoutingStrategies.Bubble);
        }

        private Interactive _ContextMenuRoot;

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _ContextMenuRoot = VisualRoot as Interactive;
            _ContextMenuRoot?.AddHandler(InputElement.PointerReleasedEvent, OnRootPointerReleased, RoutingStrategies.Tunnel);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _ContextMenuRoot?.RemoveHandler(InputElement.PointerReleasedEvent, OnRootPointerReleased);
            _ContextMenuRoot = null;
            base.OnDetachedFromVisualTree(e);
        }

        protected override Type StyleKeyOverride => typeof(VBComboBox);

        protected override void OnInitialized()
        {
            base.OnInitialized();
            UpdateHasValueState();
        }

        private bool _HasValueStatePending = false;

        /// <summary>
        /// Evaluates whether a value is selected and updates the HasSelectedValue property
        /// as well as the :has-value / :no-value pseudo classes.
        /// 
        /// The evaluation is coalesced (posted to the dispatcher), because a single user
        /// selection triggers a cascade of property changes:
        /// 1. SelectedItem/SelectedValue change (selection committed)
        /// 2. OnSelectedItemChanged() mutates ACAccessComposite (= ItemsSource), which can
        ///    transiently reset SelectedValue/SelectedItem to null (the removed item was
        ///    the selected one)
        /// 3. The TwoWay VBContent binding writes the value to the source and the source
        ///    change is pushed back
        /// Evaluating synchronously at step 1 or 2 sees intermediate null values, which
        /// wrongly removes the :has-value pseudo class (and with it ComboBoxBorderRequired).
        /// Posting ensures that only the final settled value is evaluated.
        /// </summary>
        private void UpdateHasValueState()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(UpdateHasValueState, DispatcherPriority.Normal);
                return;
            }

            if (_HasValueStatePending)
                return;
            _HasValueStatePending = true;
            Dispatcher.UIThread.Post(() =>
            {
                _HasValueStatePending = false;
                bool hasValue = SelectedValue != null || SelectedItem != null;
                HasSelectedValue = hasValue;
                PseudoClasses.Set(HasValuePseudoClass, hasValue);
                PseudoClasses.Set(NoValuePseudoClass, !hasValue);

                // Re-evaluate the ControlMode in this deferred, settled state. During the
                // synchronous selection change the TwoWay VBContent binding may not yet have
                // written the new value to the source, so GetControlModes() still sees the
                // old (null) value and resolves EnabledRequired. Whether the BSO raises a
                // follow-up notification that re-triggers UpdateControlMode depends on the
                // BSO implementation (BSOOutOffer does, BSOInvoice doesn't). Evaluating here
                // guarantees a consistent re-resolution for all BSOs.
                UpdateControlMode();
            }, DispatcherPriority.Normal);
        }

        protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
        {
            base.OnApplyTemplate(e);
            _EditableTextBoxSite2 = e.NameScope.Find("PART_EditableTextBox") as TextBox;
            if (_EditableTextBoxSite2 != null)
            {
                _EditableTextBoxSite2.GetObservable(TextBox.TextProperty).Subscribe(_ => OnEditableTextBoxTextChanged2());
                _EditableTextBoxSite2.LostFocus += _EditableTextBoxSite2_LostFocus;
            }
            _PART_TakeCount = e.NameScope.Find("PART_TakeCount") as Control;
            if (_PART_TakeCount != null)
                _PART_TakeCount.PointerPressed += _PART_TakeCount_PointerPressed;

            InitVBControl();
        }

        private void _PART_TakeCount_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (ACAccess != null && ACAccess.NavACQueryDefinition != null)
            {
                var clickCount = e.ClickCount;
                if (clickCount > 1)
                {
                    if (ACAccess.NavACQueryDefinition.TakeCount != 0)
                        ACAccess.NavACQueryDefinition.TakeCount = 0;
                    else if (Database.Root.Environment.AccessDefaultTakeCount > 0)
                        ACAccess.NavACQueryDefinition.TakeCount = Database.Root.Environment.AccessDefaultTakeCount;
                }
                else
                {
                    if (ACAccess.NavACQueryDefinition.TakeCount > 0)
                    {
                        ACAccess.NavACQueryDefinition.TakeCount *= 2;
                        NavSearchOnACAccess(true);
                    }
                    else if (Database.Root.Environment.AccessDefaultTakeCount > 0)
                        ACAccess.NavACQueryDefinition.TakeCount = Database.Root.Environment.AccessDefaultTakeCount;
                }
            }
        }

        #region Additional Styled Properties

        public static readonly StyledProperty<Global.ControlModes> ControlModeProperty
            = AvaloniaProperty.Register<VBComboBox, Global.ControlModes>(nameof(ControlMode));

        public Global.ControlModes ControlMode
        {
            get { return GetValue(ControlModeProperty); }
            set { SetValue(ControlModeProperty, value); }
        }

        public static readonly StyledProperty<bool> VisibilityFilterRowProperty
            = AvaloniaProperty.Register<VBComboBox, bool>(nameof(VisibilityFilterRow));

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public bool VisibilityFilterRow
        {
            get { return GetValue(VisibilityFilterRowProperty); }
            set { SetValue(VisibilityFilterRowProperty, value); }
        }

        public static readonly StyledProperty<string> ACCaptionProperty
            = AvaloniaProperty.Register<VBComboBox, string>(nameof(ACCaption));

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string ACCaption
        {
            get { return GetValue(ACCaptionProperty); }
            set { SetValue(ACCaptionProperty, value); }
        }

        public static readonly StyledProperty<string> ACCaptionTransProperty
            = AvaloniaProperty.Register<VBComboBox, string>(nameof(ACCaptionTrans));

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string ACCaptionTrans
        {
            get { return GetValue(ACCaptionTransProperty); }
            set { SetValue(ACCaptionTransProperty, value); }
        }

        public static readonly StyledProperty<bool> ShowCaptionProperty
            = AvaloniaProperty.Register<VBComboBox, bool>(nameof(ShowCaption), true);

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public bool ShowCaption
        {
            get { return GetValue(ShowCaptionProperty); }
            set { SetValue(ShowCaptionProperty, value); }
        }

        protected override Control CreateContainerForItemOverride(object item, int index, object recycleKey)
        {
            return new VBComboBoxItem(); // Use Avalonia's ComboBoxItem directly
        }

        protected override bool NeedsContainerOverride(object item, int index, out object recycleKey)
        {
            return NeedsContainer<VBComboBoxItem>(item, out recycleKey);
        }

        public static readonly StyledProperty<UpdateSourceTrigger> UpdateSourceTriggerProperty
            = AvaloniaProperty.Register<VBComboBox, UpdateSourceTrigger>(nameof(UpdateSourceTrigger), UpdateSourceTrigger.Default);

        [Category("VBControl")]
        public UpdateSourceTrigger UpdateSourceTrigger
        {
            get { return GetValue(UpdateSourceTriggerProperty); }
            set { SetValue(UpdateSourceTriggerProperty, value); }
        }

        #region Layout

        public static readonly StyledProperty<GridLength> WidthCaptionProperty
            = AvaloniaProperty.Register<VBComboBox, GridLength>(nameof(WidthCaption), new GridLength(15, GridUnitType.Star));

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public GridLength WidthCaption
        {
            get { return GetValue(WidthCaptionProperty); }
            set { SetValue(WidthCaptionProperty, value); }
        }

        public static readonly StyledProperty<double> WidthCaptionMaxProperty
            = AvaloniaProperty.Register<VBComboBox, double>(nameof(WidthCaptionMax), 150.0);

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public double WidthCaptionMax
        {
            get { return GetValue(WidthCaptionMaxProperty); }
            set { SetValue(WidthCaptionMaxProperty, value); }
        }

        public static readonly StyledProperty<GridLength> WidthContentProperty
            = AvaloniaProperty.Register<VBComboBox, GridLength>(nameof(WidthContent), new GridLength(20, GridUnitType.Star));

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public GridLength WidthContent
        {
            get { return GetValue(WidthContentProperty); }
            set { SetValue(WidthContentProperty, value); }
        }

        public static readonly StyledProperty<double> WidthContentMaxProperty
            = AvaloniaProperty.Register<VBComboBox, double>(nameof(WidthContentMax), Double.PositiveInfinity);

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public double WidthContentMax
        {
            get { return GetValue(WidthContentMaxProperty); }
            set { SetValue(WidthContentMaxProperty, value); }
        }

        public static readonly StyledProperty<GridLength> WidthPaddingProperty
            = AvaloniaProperty.Register<VBComboBox, GridLength>(nameof(WidthPadding), new GridLength(0));

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public GridLength WidthPadding
        {
            get { return GetValue(WidthPaddingProperty); }
            set { SetValue(WidthPaddingProperty, value); }
        }
        #endregion

        public static readonly AttachedProperty<bool> DisableContextMenuProperty =
            ContentPropertyHandler.DisableContextMenuProperty.AddOwner<VBComboBox>();

        [Category("VBControl")]
        [ACPropertyInfo(9999)]
        public bool DisableContextMenu
        {
            get { return GetValue(DisableContextMenuProperty); }
            set { SetValue(DisableContextMenuProperty, value); }
        }

        /// <summary>
        /// Represents the dependency property for IsSingleViewApp.
        /// </summary>
        public static readonly AttachedProperty<bool> IsSingleViewAppProperty =
            ContentPropertyHandler.IsSingleViewAppProperty.AddOwner<VBComboBox>();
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


        #endregion

        #region Loaded-Event

        protected bool _Initialized = false;
        private TextBox _EditableTextBoxSite2;
        private Control _PART_TakeCount;
        private INotifyPropertyChanged _ControlModeUpdateSource;
        private string _ControlModeUpdatePropertyName;
        bool _Loaded = false;
        private bool _SuppressSelectionWriteback = false;
        private bool _TextChangeInProgress = false;
        private bool _SelectionPropertyChangeInProgress = false;
        private bool _EnsureSelectionCompositePending = false;

        protected virtual void InitVBControl()
        {
            if (_Initialized || DataContext == null || ContextACObject == null)
                return;
            _Initialized = true;
            if (DisableContextMenu)
                ContextFlyout = null;

            if (String.IsNullOrEmpty(VBContent))
                return;

            try
            {
                IACType dcACTypeInfo = null;
                object dcSource = null;
                string dcPath = "";
                Global.ControlModes dcRightControlMode = Global.ControlModes.Hidden;
                if (!ContextACObject.ACUrlBinding(VBContent, ref dcACTypeInfo, ref dcSource, ref dcPath, ref dcRightControlMode))
                {
                    this.Root().Messages.LogDebug("Error00003", "VBComboBox", VBContent);
                    return;
                }
                _ACTypeInfo = dcACTypeInfo;

                // Set RightControlMode if not locally set
                if (dcRightControlMode < RightControlMode)
                {
                    RightControlMode = dcRightControlMode;
                }

                if (BSOACComponent != null)
                {
                    var binding = new Binding
                    {
                        Source = BSOACComponent,
                        Path = Const.InitState,
                        Mode = BindingMode.OneWay
                    };
                    this.Bind(ACCompInitStateProperty, binding);
                }

                System.Diagnostics.Debug.Assert(VBContent != "");

                if (IsVisible || ItemsSource == null)
                {
                    if (_ACTypeInfo == null)
                        return;
                    // Set caption if not defined in XAML
                    if (string.IsNullOrEmpty(ACCaption))
                        ACCaptionTrans = _ACTypeInfo.ACCaption;
                    else
                        ACCaptionTrans = this.Root().Environment.TranslateText(ContextACObject, ACCaption);

                    string acAccess = "";
                    ACClassProperty sourceProperty = null;
                    VBSource = VBContentPropertyInfo != null ? VBContentPropertyInfo.GetACSource(VBSource, out acAccess, out sourceProperty) : VBSource;
                    IACType dsACTypeInfo = null;
                    object dsSource = null;
                    string dsPath = "";
                    Global.ControlModes dsRightControlMode = Global.ControlModes.Hidden;

                    if (sourceProperty != null && sourceProperty.IsStatic)
                    {
                        if (!sourceProperty.GetBindingForStaticProperty(ref dsSource, ref dsPath, ref dsRightControlMode))
                        {
                            this.Root().Messages.LogDebug("Error00004", "VBComboBox", VBSource + " " + VBContent);
                            return;
                        }
                        dsACTypeInfo = sourceProperty;
                    }
                    else if (!ContextACObject.ACUrlBinding(VBSource, ref dsACTypeInfo, ref dsSource, ref dsPath, ref dsRightControlMode))
                    {
                        if (!BSOACComponent.ACUrlBinding(VBSource, ref dsACTypeInfo, ref dsSource, ref dsPath, ref dsRightControlMode))
                        {
                            this.Root().Messages.LogDebug("Error00004", "VBComboBox", VBSource + " " + VBContent);
                            return;
                        }
                    }

                    if (!String.IsNullOrEmpty(VBAccess))
                        acAccess = VBAccess;
                    // If no Access (IAccess) is defined in BSO, use global ACQueryDefinition
                    if (string.IsNullOrEmpty(acAccess))
                    {
                        if (dsACTypeInfo != null)
                        {
                            _ = VBContentPropertyInfo != null ? VBContentPropertyInfo.GetACSource(VBSource, out acAccess, out sourceProperty) : VBSource;
                        }
                        if (string.IsNullOrEmpty(acAccess))
                        {
                            if (dsACTypeInfo != null && dsACTypeInfo.ValueTypeACClass != null)
                            {
                                ACClass queryType = dsACTypeInfo.ValueTypeACClass.PrimaryNavigationquery();
                                if (queryType != null)
                                {
                                    ACQueryDefinition queryDef = this.Root().Queries.CreateQueryByClass(null, queryType, queryType.ACIdentifier, true);
                                    if (queryDef != null)
                                    {
                                        IACObjectWithInit initObject = ContextACObject as IACObjectWithInit;
                                        if (initObject == null)
                                            initObject = BSOACComponent;

                                        bool isObjectSet =    (dsPath.StartsWith(nameof(Database) + ".") || (dsSource != null && dsSource is IACEntityObjectContext))
                                                           && dsACTypeInfo is ACClassProperty 
                                                           && (dsACTypeInfo as ACClassProperty).ObjectGenericType == typeof(DbSet<>);
                                        if (initObject != null && isObjectSet)
                                            ACAccess = queryDef.NewAccess("VBComboBox", initObject, dsSource as IACObject);
                                        else
                                            ACQueryDefinition = queryDef;
                                    }
                                }
                            }
                            else if (ContextACObject is IACContainer && String.IsNullOrEmpty(VBSource))
                            {
                                IACContainer container = ContextACObject as IACContainer;
                                if (container != null)
                                {
                                    if (container.ValueTypeACClass.ACKind == Global.ACKinds.TACEnum
                                        && container.ValueTypeACClass.ObjectType != null)
                                    {
                                        if (container.ValueTypeACClass.ACValueListForEnum == null)
                                        {
                                            VBSource = ACUrlHelper.CreateACSourceForObjectDataProvider(Const.MN_GetEnumList, container.ValueTypeACClass.ObjectType.AssemblyQualifiedName, container.ValueTypeACClass.ObjectType.AssemblyQualifiedName);
                                            if (!BSOACComponent.ACUrlBinding(VBSource, ref dsACTypeInfo, ref dsSource, ref dsPath, ref dsRightControlMode))
                                                return;
                                        }
                                        else
                                        {
                                            dsSource = container.ValueTypeACClass.ACValueListForEnum;
                                            if (String.IsNullOrEmpty(dcPath))
                                                dcPath = Const.Value;
                                            if (String.IsNullOrEmpty(VBShowColumns))
                                                VBShowColumns = Const.ACCaptionPrefix;
                                        }
                                    }
                                }
                            }
                        }
                        else
                        {
                            ACAccess = ContextACObject.ACUrlCommand(acAccess) as IAccess;
                        }
                    }
                    // Otherwise use ACQueryDefinition from BSO
                    else
                    {
                        ACAccess = ContextACObject.ACUrlCommand(acAccess) as IAccess;
                    }

                    List<ACColumnItem> vbShowColumns = null;
                    if (ACQueryDefinition != null)
                        vbShowColumns = ACQueryDefinition.GetACColumns(this.VBShowColumns);
                    else
                        vbShowColumns = ACQueryDefinition.BuildACColumnsFromVBSource(this.VBShowColumns);

                    if ((vbShowColumns == null || !vbShowColumns.Any()) && (dsACTypeInfo == null || dsACTypeInfo.ObjectType != typeof(string)))
                    {
                        this.Root().Messages.LogDebug("Error00005", "VBComboBox", VBShowColumns + " " + VBContent);
                        return;
                    }

                    if (dsACTypeInfo is ACClassMethod)
                    {
                        ObjectDataProvider odp = ObjectDataProviderExtension.CreateObjectDataProvider(VBSource, dsSource, dsPath);
                        Binding binding = new Binding();
                        binding.Source = odp;
                        binding.Path = nameof(odp.Data); // In Avalonia, we need to explicitly bind to the Data property
                        this.Bind(ComboBox.ItemsSourceProperty, binding);
                    }
                    else
                    {
                        if (dsPath.StartsWith(Const.ContextDatabase + ".") || (dsSource != null && dsSource is IACEntityObjectContext))
                        {
                            if (NavSearchOnACAccess())
                            {
                                InitializeAccessComposite(ACAccess, nameof(IAccess.NavObjectList));
                            }
                            else
                            {
                                if (dsSource != null && dsSource is IACEntityObjectContext dbContext)
                                {
                                    if (dbContext.IsACSelectSupported(ACQueryDefinition))
                                    {
                                        IQueryable result = dbContext.ACSelect(ACQueryDefinition, dsPath);
                                        if (result == null)
                                        {
                                            string msg = "ACSelect returned null for query: " + ACQueryDefinition;
                                            if (datamodel.Database.Root != null && datamodel.Database.Root.Messages != null && datamodel.Database.Root.InitState == ACInitState.Initialized)
                                                datamodel.Database.Root.Messages.LogException("VBComboBox", "InitVBControl(6)", msg);                                            
                                            return;
                                        }
                                        var binding = new Binding
                                        {
                                            Source = result.AsArrayList()
                                        };
                                        this.Bind(ItemsSourceProperty, binding);
                                    }
                                    else
                                    {
                                        BindDirectlyToSource(dsSource, dsPath, dsACTypeInfo);
                                    }
                                }
                                else
                                {
                                    Type t = dsSource.GetType();
                                    PropertyInfo pi = t.GetProperty(Const.ContextDatabase);

                                    var lastPath = dsPath.Substring(9);
                                    var database = pi.GetValue(dsSource, null) as IACObject;
                                    IQueryable result = database.ACSelect(ACQueryDefinition, lastPath);
                                    var binding = new Binding
                                    {
                                        Source = result.AsArrayList()
                                    };
                                    this.Bind(ItemsSourceProperty, binding);
                                }
                            }
                        }
                        else
                        {
                            BindDirectlyToSource(dsSource, dsPath, dsACTypeInfo);
                        }
                    }

                    string textPath = "";
                    string selectedValuePath = null;
                    bool isACValueItem = false;
                    if (ItemTemplate == null && vbShowColumns != null)
                    {
                        ResolveSearchPath(vbShowColumns, dsACTypeInfo, dcACTypeInfo, out textPath, out isACValueItem, out selectedValuePath);
                        var template = new FuncDataTemplate<object>((value, namescope) =>
                        {
                            StackPanel factorySP = new StackPanel();
                            factorySP.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

                            int columnCount = 0;
                            int maxColumnCount = vbShowColumns.Count();
                            if (String.IsNullOrEmpty(VBShowColumns) && maxColumnCount >= 3)
                                maxColumnCount = 3;
                            double maxColWidth = 600 / maxColumnCount;
                            if (maxColWidth > 200)
                                maxColWidth = 200;
                            else if (maxColWidth < 25)
                                maxColWidth = 25;

                            foreach (var dataShowColumn in vbShowColumns)
                            {
                                IACType dsColACTypeInfo = dsACTypeInfo;
                                object dsColSource = null;
                                string dsColPath = "";
                                Global.ControlModes dsColRightControlMode = Global.ControlModes.Hidden;

                                if (dcACTypeInfo.ObjectType.IsEnum)
                                {
                                    dsColPath = dataShowColumn.PropertyName;
                                }
                                else if (!dsACTypeInfo.ACType.ACUrlBinding(dataShowColumn.PropertyName, ref dsColACTypeInfo, ref dsColSource, ref dsColPath, ref dsColRightControlMode))
                                {
                                    if (dsColACTypeInfo.ObjectType == typeof(ACValueItem))
                                    {
                                        TextBlock factoryTextBlock = new TextBlock();
                                        Binding binding1 = new Binding();
                                        binding1.Path = dataShowColumn.ACIdentifier;
                                        binding1.Mode = BindingMode.OneWay;
                                        factoryTextBlock.Bind(TextBlock.TextProperty, binding1);
                                        factoryTextBlock.SetValue(TextBlock.WidthProperty, maxColWidth);
                                        //factoryTextBlock.SetValue(Grid.ColumnProperty, columnCount);
                                        factorySP.Children.Add(factoryTextBlock);
                                        break;
                                    }
                                    continue;
                                }
                                else
                                {
                                    if (dsColACTypeInfo.ValueTypeACClass.ACKind != Global.ACKinds.TACLRBaseTypes)
                                    {
                                        if (dsColACTypeInfo.ValueTypeACClass.GetColumns(1).Count > 0)
                                            dsColPath += "." + dsColACTypeInfo.ValueTypeACClass.GetColumns(1).First().ACIdentifier;
                                    }
                                }
                                if (dsColACTypeInfo != null && dsColACTypeInfo.ObjectType == typeof(bool))
                                {
                                    VBCheckBox factoryTextBlock = new VBCheckBox();

                                    Binding binding1 = new Binding();
                                    binding1.Path = dsColPath;
                                    binding1.Mode = BindingMode.OneWay;
                                    maxColWidth = 30;
                                    factoryTextBlock.Bind(CheckBox.IsCheckedProperty, binding1);
                                    factoryTextBlock.SetValue(CheckBox.IsEnabledProperty, false);
                                    factoryTextBlock.SetValue(CheckBox.WidthProperty, maxColWidth);
                                    factoryTextBlock.SetValue(VBCheckBox.ShowCaptionProperty, false);
                                    factorySP.Children.Add(factoryTextBlock);
                                }
                                else
                                {
                                    TextBlock factoryTextBlock = new TextBlock();
                                    Binding binding1 = new Binding();
                                    binding1.Path = dsColPath;
                                    binding1.Mode = BindingMode.OneWay;
                                    factoryTextBlock.Bind(TextBlock.TextProperty, binding1);
                                    factoryTextBlock.SetValue(TextBlock.WidthProperty, maxColWidth);
                                    factorySP.Children.Add(factoryTextBlock);
                                }
                                columnCount++;
                                if (columnCount >= maxColumnCount)
                                    break;
                            }
                            return factorySP;
                        } 
                        );
                        ItemTemplate = template;
                    }
                    // Handle display columns
                    else if (vbShowColumns != null && vbShowColumns.Count > 0)
                    {
                        IACType dsColACTypeInfo = dsACTypeInfo;
                        object dsColSource = null;
                        string dsColPath = "";
                        Global.ControlModes dsColRightControlMode = Global.ControlModes.Hidden;
                        var dataShowColumn = vbShowColumns.FirstOrDefault();

                        if (dcACTypeInfo.ObjectType.IsEnum)
                        {
                            dsColPath = dataShowColumn.PropertyName;
                        }
                        if (dsACTypeInfo.ACType.ACUrlBinding(dataShowColumn.PropertyName, ref dsColACTypeInfo, ref dsColSource, ref dsColPath, ref dsColRightControlMode))
                        {
                            if (dsColACTypeInfo.ValueTypeACClass.ACKind != Global.ACKinds.TACLRBaseTypes)
                            {
                                if (dsColACTypeInfo.ValueTypeACClass.GetColumns(1).Count > 0)
                                    dsColPath += "." + dsColACTypeInfo.ValueTypeACClass.GetColumns(1).First().ACIdentifier;
                            }
                        }
                        textPath = dsColPath;
                    }

                    //SetTextBinding
                    if (!this.IsSet(TextSearch.TextBindingProperty) && !string.IsNullOrEmpty(textPath))
                    {
                        SetValue(TextSearch.TextBindingProperty, new Binding
                        {
                            Path = textPath//,
                            //Mode = BindingMode.OneWay
                        });
                    }

                    //string currentTextPath = GetValue(TextSearch.TextProperty) as string;
                    //if (String.IsNullOrEmpty(currentTextPath))
                    //    SetValue(TextSearch.TextProperty, textPath);

                    // Special handling for enum, as here always an IEnumerable<ACValueItem> is generated as data source
                    if (dcACTypeInfo.ObjectType.IsEnum || isACValueItem)
                    {
                        this.SelectedValueBinding = new Binding(Const.Value);

                        var binding2 = new Binding
                        {
                            Source = dcSource,
                            Path = dcPath,
                            Mode = BindingMode.TwoWay
                        };
                        this.Bind(SelectedValueProperty, binding2);
                    }
                    else
                    {
                        if (!String.IsNullOrEmpty(selectedValuePath))
                            this.SelectedValueBinding = new Binding(selectedValuePath);

                        _SelectionWriteBackEnabled = dcACTypeInfo is ACClassProperty acProp && acProp.IsInput;
                        // Bind through SelectedItemSourceProperty for both input and read-only properties.
                        // This allows the value coming from the model to be inserted into ACAccessComposite
                        // before it is assigned to SelectedItem (Avalonia resets SelectedItem to null when
                        // the value is not contained in ItemsSource - e.g. a query result truncated by TakeCount).
                        var binding2 = new Binding
                        {
                            Source = dcSource,
                            Path = dcPath,
                            Mode = _SelectionWriteBackEnabled ? BindingMode.TwoWay : BindingMode.OneWay
                        };
                        this.Bind(SelectedItemSourceProperty, binding2);
                    }
                }

                if (AutoFocus)
                {
                    Focus();
                }

                AttachControlModeUpdateSource(dcSource);
            }
            catch (Exception e)
            {
                string msg = e.Message;
                if (e.InnerException != null && e.InnerException.Message != null)
                    msg += " Inner:" + e.InnerException.Message;

                if (datamodel.Database.Root != null && datamodel.Database.Root.Messages != null && datamodel.Database.Root.InitState == ACInitState.Initialized)
                    datamodel.Database.Root.Messages.LogException("VBComboBox", "InitVBControl(10)", msg);
            }
        }

        private void BindDirectlyToSource(object dsSource, string dsPath, IACType dsACTypeInfo)
        {
            if (ACAccess != null)
            {
                InitializeAccessComposite(dsSource, dsPath);
            }
            else
            {
                // Fill list area of combobox
                var binding = new Binding
                {
                    Source = dsSource
                };
                if (!string.IsNullOrEmpty(dsPath))
                {
                    binding.Path = dsPath;
                }
                this.Bind(ItemsSourceProperty, binding);
            }
        }

        private void InitializeAccessComposite(object listSource, string listPath)
        {
            DetachAccessCompositeListSource();
            _CompositeExtraItem = null;
            ACAccessComposite = new ObservableCollection<object>();

            this.Bind(ItemsSourceProperty, new Binding
            {
                Source = this,
                Path = nameof(ACAccessComposite),
                Mode = BindingMode.OneWay
            });

            if (listSource == null)
            {
                RebuildAccessComposite(null);
                return;
            }

            if (string.IsNullOrEmpty(listPath))
                SetValue(AccessCompositeListSourceProperty, listSource as IEnumerable);
            else
            {
                this.Bind(AccessCompositeListSourceProperty, new Binding
                {
                    Source = listSource,
                    Path = listPath,
                    Mode = BindingMode.OneWay
                });
            }
        }

        private void OnAccessCompositeListSourceChanged(IEnumerable newList)
        {
            AttachObservedListCollection(newList);
            if (!_IsRebuildingAccessComposite)
                RebuildAccessComposite(newList);
        }

        private void AttachObservedListCollection(IEnumerable list)
        {
            INotifyCollectionChanged collection = list as INotifyCollectionChanged;
            if (ReferenceEquals(_ObservedListCollection, collection))
                return;

            if (_ObservedListCollection != null)
                _ObservedListCollection.CollectionChanged -= ObservedListCollection_CollectionChanged;

            _ObservedListCollection = collection;

            if (_ObservedListCollection != null)
                _ObservedListCollection.CollectionChanged += ObservedListCollection_CollectionChanged;
        }

        private void DetachAccessCompositeListSource()
        {
            _IsRebuildingAccessComposite = true;
            try
            {
                ClearValue(AccessCompositeListSourceProperty);
            }
            finally
            {
                _IsRebuildingAccessComposite = false;
            }

            if (_ObservedListCollection != null)
            {
                _ObservedListCollection.CollectionChanged -= ObservedListCollection_CollectionChanged;
                _ObservedListCollection = null;
            }
        }

        private void ObservedListCollection_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (_IsRebuildingAccessComposite)
                return;

            IEnumerable list = sender as IEnumerable ?? GetValue(AccessCompositeListSourceProperty);
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => RebuildAccessComposite(list), DispatcherPriority.Normal);
                return;
            }
            RebuildAccessComposite(list);
        }

        private void RebuildAccessComposite(IEnumerable listItems)
        {
            if (ACAccessComposite == null || _IsRebuildingAccessComposite)
                return;

            if (_SelectionPropertyChangeInProgress)
            {
                // Replacing ItemsSource while Avalonia's SelectionModel is committing a selection
                // change corrupts its internal state. Defer the refresh until the selection change
                // has completed.
                Dispatcher.UIThread.Post(() =>
                {
                    if (ACAccessComposite != null)
                        RebuildAccessComposite(GetValue(AccessCompositeListSourceProperty));
                }, DispatcherPriority.Normal);
                return;
            }

            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => RebuildAccessComposite(listItems), DispatcherPriority.Normal);
                return;
            }

            _IsRebuildingAccessComposite = true;
            try
            {
                object selectedValue = GetCurrentSourceValue();
                ObservableCollection<object> composite = new ObservableCollection<object>();
                if (listItems != null)
                {
                    foreach (object item in listItems)
                        composite.Add(item);
                }

                _CompositeExtraItem = null;
                if (selectedValue != null && !ContainsCompositeItem(composite, selectedValue))
                {
                    composite.Add(selectedValue);
                    _CompositeExtraItem = selectedValue;
                }

                ACAccessComposite = composite;
            }
            finally
            {
                _IsRebuildingAccessComposite = false;
            }
        }

        private void EnsureSelectedItemInAccessComposite(object item)
        {
            if (ACAccessComposite == null)
                return;

            if (item == null)
            {
                if (_CompositeExtraItem == null)
                    return;
            }
            else if (Equals(_CompositeExtraItem, item))
            {
                return;
            }
            else if (_CompositeExtraItem == null && ContainsCompositeItem(ACAccessComposite, item))
            {
                return;
            }

            _ACAccessCompositeChanging = true;
            try
            {
                RemoveExtraSelectedItem();
                if (item != null && !ContainsCompositeItem(ACAccessComposite, item))
                {
                    ACAccessComposite.Add(item);
                    _CompositeExtraItem = item;
                }
            }
            catch (Exception ec)
            {
                string msg = ec.Message;
                if (ec.InnerException != null && ec.InnerException.Message != null)
                    msg += " Inner:" + ec.InnerException.Message;

                if (datamodel.Database.Root != null && datamodel.Database.Root.Messages != null && datamodel.Database.Root.InitState == ACInitState.Initialized)
                    datamodel.Database.Root.Messages.LogException("VBComboBox", "EnsureSelectedItemInAccessComposite", msg);
            }
            finally
            {
                _ACAccessCompositeChanging = false;
            }
        }

        private void RemoveExtraSelectedItem()
        {
            if (ACAccessComposite == null || _CompositeExtraItem == null)
                return;

            object extraItem = _CompositeExtraItem;
            _CompositeExtraItem = null;
            for (int i = ACAccessComposite.Count - 1; i >= 0; i--)
            {
                if (Equals(ACAccessComposite[i], extraItem))
                {
                    ACAccessComposite.RemoveAt(i);
                    break;
                }
            }
        }

        private static bool ContainsCompositeItem(ICollection<object> items, object item)
        {
            foreach (object existingItem in items)
            {
                if (Equals(existingItem, item))
                    return true;
            }
            return false;
        }

        private object GetCurrentSourceValue()
        {
            if (IsSet(SelectedItemSourceProperty))
                return GetValue(SelectedItemSourceProperty);

            if (_Initialized && ContextACObject != null && !String.IsNullOrEmpty(VBContent))
            {
                try
                {
                    return ContextACObject.ACUrlCommand(VBContent);
                }
                catch
                {
                }
            }
            return null;
        }

        public void ResolveSearchPath(List<ACColumnItem> vbShowColumns, IACType dsACTypeInfo, IACType dcACTypeInfo, out string textPath, out bool isACValueItem, out string selectedValuePath)
        {
            textPath = "";
            selectedValuePath = null;
            isACValueItem = false;

            int columnCount = 0;
            int maxColumnCount = vbShowColumns.Count();
            if (String.IsNullOrEmpty(VBShowColumns) && maxColumnCount >= 3)
                maxColumnCount = 3;

            foreach (var dataShowColumn in vbShowColumns)
            {
                IACType dsColACTypeInfo = dsACTypeInfo;
                object dsColSource = null;
                string dsColPath = "";
                Global.ControlModes dsColRightControlMode = Global.ControlModes.Hidden;

                if (dcACTypeInfo.ObjectType.IsEnum)
                {
                    dsColPath = dataShowColumn.PropertyName;
                }
                else if (!dsACTypeInfo.ACType.ACUrlBinding(dataShowColumn.PropertyName, ref dsColACTypeInfo, ref dsColSource, ref dsColPath, ref dsColRightControlMode))
                {
                    if (dsColACTypeInfo.ObjectType == typeof(ACValueItem))
                    {
                        isACValueItem = true;
                        selectedValuePath = Const.Value;
                        textPath = dataShowColumn.ACIdentifier;
                        break;
                    }
                    continue;
                }
                else
                {
                    if (dsColACTypeInfo.ValueTypeACClass.ACKind != Global.ACKinds.TACLRBaseTypes)
                    {
                        if (dsColACTypeInfo.ValueTypeACClass.GetColumns(1).Count > 0)
                            dsColPath += "." + dsColACTypeInfo.ValueTypeACClass.GetColumns(1).First().ACIdentifier;
                    }
                }
                if (columnCount == 0)
                    textPath = dsColPath;
                columnCount++;
                if (columnCount >= maxColumnCount)
                    break;
            }
        }

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);
            InitVBControl();
            if (_Loaded)
                return;

            if (BSOACComponent != null && !String.IsNullOrEmpty(VBContent))
            {
                var boundedValue = this.GetBindingObservable(ItemsSourceProperty);
                // Handle bound object reference for WPF compatibility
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

        /// <param name="bso">The bound BSOACComponent</param>
        public virtual void DeInitVBControl(IACComponent bso)
        {
            if (!_Initialized)
                return;
            if (bso != null && bso is IACBSO)
                (bso as IACBSO).RemoveWPFRef(this.GetHashCode());

            _Initialized = false;
            DetachControlModeUpdateSource();
            if (_EditableTextBoxSite2 != null)
            {
                _EditableTextBoxSite2.LostFocus -= _EditableTextBoxSite2_LostFocus;
            }
            _EditableTextBoxSite2 = null;
            if (_PART_TakeCount != null)
                _PART_TakeCount.PointerPressed -= _PART_TakeCount_PointerPressed;
            _PART_TakeCount = null;
            _ACTypeInfo = null;
            ACAccess = null;

            DetachAccessCompositeListSource();
            _CompositeExtraItem = null;
            _SelectionWriteBackEnabled = false;
            this.ClearAllBindings();
            _LastKnownBSOACComponent = null;
            ItemsSource = null;
            ACAccessComposite = null;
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

        #region Event-Handling

        private void OnRootPointerReleased(object sender, PointerReleasedEventArgs e)
        {
            if (e.Handled || e.InitialPressMouseButton != MouseButton.Right || !IsVisible)
                return;

            Point point = e.GetPosition(this);
            if (point.X < 0 || point.Y < 0 || point.X >= Bounds.Width || point.Y >= Bounds.Height)
                return;

            if (DisableContextMenu)
            {
                e.Handled = true;
                return;
            }

            if (ContextACObject == null || BSOACComponent == null)
                return;

            TryOpenContextMenu(point);
            e.Handled = true;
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

            if (!e.TryGetPosition(this, out Point point))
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
            ContextMenu.Open(this);
            return true;
        }

        private void OnSelectedItemChanged()
        {
            if (_SuppressSelectionWriteback)
            {
                UpdateHasValueState();
                return;
            }

            UpdateHasValueState();
            UpdateControlMode();
            if (ACAccessComposite != null && !_ACAccessCompositeChanging)
                ScheduleEnsureSelectedItemInAccessComposite();
        }

        private void ScheduleEnsureSelectedItemInAccessComposite()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (ACAccessComposite != null && !_ACAccessCompositeChanging)
                        EnsureSelectedItemInAccessComposite(SelectedItem);
                }, DispatcherPriority.Normal);
                return;
            }

            if (_EnsureSelectionCompositePending)
                return;
            _EnsureSelectionCompositePending = true;
            // Mutating ItemsSource synchronously from a selection change handler runs while
            // Avalonia's SelectionModel is still committing the change and corrupts its state.
            Dispatcher.UIThread.Post(() =>
            {
                _EnsureSelectionCompositePending = false;
                if (ACAccessComposite != null && !_ACAccessCompositeChanging)
                    EnsureSelectedItemInAccessComposite(SelectedItem);
            }, DispatcherPriority.Normal);
        }

        private void AttachControlModeUpdateSource(object source)
        {
            DetachControlModeUpdateSource();
            _ControlModeUpdatePropertyName = ResolveControlModeUpdatePropertyName();
            if (string.IsNullOrEmpty(_ControlModeUpdatePropertyName))
                return;

            if (source is INotifyPropertyChanged notifySource)
            {
                _ControlModeUpdateSource = notifySource;
                _ControlModeUpdateSource.PropertyChanged += ControlModeUpdateSource_PropertyChanged;
            }
        }

        private void DetachControlModeUpdateSource()
        {
            if (_ControlModeUpdateSource != null)
            {
                _ControlModeUpdateSource.PropertyChanged -= ControlModeUpdateSource_PropertyChanged;
                _ControlModeUpdateSource = null;
            }
            _ControlModeUpdatePropertyName = null;
        }

        private string ResolveControlModeUpdatePropertyName()
        {
            if (string.IsNullOrEmpty(VBContent))
                return null;

            int separatorIndex = VBContent.IndexOf('\\');
            return separatorIndex <= 0 ? VBContent : VBContent.Substring(0, separatorIndex);
        }

        private void ControlModeUpdateSource_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(_ControlModeUpdatePropertyName))
                return;

            if (!string.IsNullOrEmpty(e.PropertyName)
                && !string.Equals(e.PropertyName, _ControlModeUpdatePropertyName, StringComparison.Ordinal))
                return;

            UpdateControlMode();
        }

        protected virtual void OnEditableTextBoxTextChanged2()
        {
            // In Avalonia ComboBox, IsEditable property doesn't exist the same way
            // We'll check if we can edit by checking if _EditableTextBoxSite2 is not null
            if (_EditableTextBoxSite2 == null)
            {
                return;
            }
        }

        void _EditableTextBoxSite2_LostFocus(object sender, RoutedEventArgs e)
        {
            // In Avalonia ComboBox, IsEditable property doesn't exist the same way
            if (_EditableTextBoxSite2 == null)
            {
                return;
            }
            if (SelectedItem == null
                && ACAccessComposite != null
                && _CompositeExtraItem == null
                && ACAccess != null
                && !String.IsNullOrEmpty(_EditableTextBoxSite2.Text)
                && ACAccess.NavACQueryDefinition.TakeCount > 0)
            {
                object foundItem = ACAccess.OneTimeSearchFirstOrDefault(_EditableTextBoxSite2.Text);
                if (foundItem != null)
                {
                    EnsureSelectedItemInAccessComposite(foundItem);
                    SelectedItem = foundItem;
                }
                else
                {
                    _EditableTextBoxSite2.Text = null;
                }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (e.Handled)
                return;

            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.Delete)
            {
                SelectedIndex = -1;
                e.Handled = true;
            }
            else if (e.Key == Key.F3)
            {
                Filter();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                TopLevel.GetTopLevel(this)?.FocusManager?.TryMoveFocus(
                    NavigationDirection.Next,
                    new FindNextElementOptions { FocusedElement = this });
                e.Handled = true;
            }
        }

        // Workaround. Because Textbox sets in  OnTextInput(TextInputEventArgs e) e.Handled = true;
        private void HandleTextInputForSearch(TextInputEventArgs e)
        {
            if (!IsTextSearchEnabled)
                return;

            if (e.Handled)
                e.Handled = false;
            OnTextInput(e);

        }

        #endregion

        #region IDataField Members

        public static readonly StyledProperty<string> VBContentProperty
            = AvaloniaProperty.Register<VBComboBox, string>(nameof(VBContent));

        /// <summary>By setting a ACUrl in XAML, the Control resolves it by calling the IACObject.ACUrlBinding()-Method. 
        /// The ACUrlBinding()-Method returns a Source and a Path which the Control use to create a WPF-Binding to bind the right value and set the WPF-DataContext.
        /// ACUrl's can be either absolute or relative to the DataContext of the parent WPFControl (or the ContextACObject of the parent IACInteractiveObject)</summary>
        /// <value>Relative or absolute ACUrl</value>
        [Category("VBControl")]
        public string VBContent
        {
            get { return GetValue(VBContentProperty); }
            set { SetValue(VBContentProperty, value); }
        }

        /// <summary>Unique Identifier in a Parent-/Child-Relationship.</summary>
        /// <value>The Unique Identifier as string</value>
        public string ACIdentifier
        {
            get { return Name; }
            set { Name = value; }
        }
        #endregion

        #region IVBSource Members

        public static readonly StyledProperty<string> VBSourceProperty
            = AvaloniaProperty.Register<VBComboBox, string>(nameof(VBSource));

        /// <summary>
        /// Represents the property in which you enter the name of BSO's list property marked with [ACPropertyList(...)] attribute. In usage with ACPropertySelected with same ACGroup,
        /// this property is not necessary to be setted. Only if you want to use different list instead, you must set this property to name of that list which must be marked with ACPropertyList attribute.
        /// </summary>
        [Category("VBControl")]
        public string VBSource
        {
            get { return GetValue(VBSourceProperty); }
            set { SetValue(VBSourceProperty, value); }
        }

        private string _DataShowColumns;
        /// <summary>
        /// Determines which properties of bounded object will be shown in VBComboBox. XAML sample: VBShowColumns="PropName1,PropName2,PropName3"
        /// </summary>
        [Category("VBControl")]
        public string VBShowColumns
        {
            get { return _DataShowColumns; }
            set { _DataShowColumns = value; }
        }

        /// <summary>
        /// Determines which columns will be disabled in VBComboBox.
        /// </summary>
        [Category("VBControl")]
        public string VBDisabledColumns { get; set; }

        private string _DataChilds;

        public string VBChilds
        {
            get { return _DataChilds; }
            set { _DataChilds = value; }
        }

        public static readonly StyledProperty<string> VBAccessProperty
            = AvaloniaProperty.Register<VBComboBox, string>(nameof(VBAccess));

        [Category("VBControl")]
        public string VBAccess
        {
            get { return GetValue(VBAccessProperty); }
            set { SetValue(VBAccessProperty, value); }
        }

        public static readonly StyledProperty<ACQueryDefinition> ACQueryDefinitionProperty = 
            AvaloniaProperty.Register<VBComboBox, ACQueryDefinition>(nameof(ACQueryDefinition));

        public ACQueryDefinition ACQueryDefinition
        {
            get { return GetValue(ACQueryDefinitionProperty); }
            private set { SetValue(ACQueryDefinitionProperty, value); }
        }

        public static readonly StyledProperty<IAccess> ACAccessProperty = 
            AvaloniaProperty.Register<VBComboBox, IAccess>(nameof(ACAccess));

        public IAccess ACAccess
        {
            get { return GetValue(ACAccessProperty); }
            private set
            {
                SetValue(ACAccessProperty, value);
                if (value != null)
                {
                    ACQueryDefinition = value.NavACQueryDefinition;
                    if (_PART_TakeCount != null)
                        _PART_TakeCount.IsVisible = true;
                }
                else if (_PART_TakeCount != null)
                    _PART_TakeCount.IsVisible = false;
            }
        }

        public static readonly StyledProperty<ObservableCollection<object>> ACAccessCompositeProperty = 
            AvaloniaProperty.Register<VBComboBox, ObservableCollection<object>>(nameof(ACAccessComposite));

        public ObservableCollection<object> ACAccessComposite
        {
            get { return GetValue(ACAccessCompositeProperty); }
            set { SetValue(ACAccessCompositeProperty, value); }
        }

        private static readonly StyledProperty<IEnumerable> AccessCompositeListSourceProperty =
            AvaloniaProperty.Register<VBComboBox, IEnumerable>("AccessCompositeListSource");

        private bool _ACAccessCompositeChanging = false;
        private INotifyCollectionChanged _ObservedListCollection;
        private object _CompositeExtraItem;
        private bool _IsRebuildingAccessComposite;
        private bool _SelectionWriteBackEnabled;

        #endregion

        #region IDataContent Members

        public IACObject ContextACObject
        {
            get { return DataContext as IACObject; }
        }

        public static readonly AttachedProperty<IACBSO> BSOACComponentProperty = ContentPropertyHandler.BSOACComponentProperty.AddOwner<VBComboBox>();

        public IACBSO BSOACComponent
        {
            get { return GetValue(BSOACComponentProperty); }
            set { SetValue(BSOACComponentProperty, value); }
        }

        public static readonly StyledProperty<ACUrlCmdMessage> ACUrlCmdMessageProperty =
            AvaloniaProperty.Register<VBComboBox, ACUrlCmdMessage>(nameof(ACUrlCmdMessage));

        public ACUrlCmdMessage ACUrlCmdMessage
        {
            get { return GetValue(ACUrlCmdMessageProperty); }
            set { SetValue(ACUrlCmdMessageProperty, value); }
        }

        public static readonly StyledProperty<ACInitState> ACCompInitStateProperty =
            AvaloniaProperty.Register<VBComboBox, ACInitState>(nameof(ACCompInitState));

        public ACInitState ACCompInitState
        {
            get { return GetValue(ACCompInitStateProperty); }
            set { SetValue(ACCompInitStateProperty, value); }
        }

        /// <summary>
        /// Avalonia's ComboBox.OnGotFocus focuses the editable TextBox and calls SelectAll().
        /// This happens not only when the user tabs into the control, but also each time the
        /// dropdown opens or closes (focus bounces between the ComboBox and the popup's item
        /// container), which paints a selection-highlight rectangle behind the text.
        /// So we deliberately do NOT call the base implementation here - we only focus the
        /// TextBox. CollapseEditableTextBoxSelection keeps the caret at the end instead.
        /// </summary>
        protected override void OnGotFocus(FocusChangedEventArgs e)
        {
            if (IsEditable && _EditableTextBoxSite2 != null)
            {
                _EditableTextBoxSite2.Focus();
                int len = _EditableTextBoxSite2.Text?.Length ?? 0;
                _EditableTextBoxSite2.SelectionStart = len;
                _EditableTextBoxSite2.SelectionEnd = len;
            }
        }

        /// <summary>
        /// After an item was picked, Avalonia's ComboBox.OnGotFocus focuses the editable TextBox
        /// and calls SelectAll(), which leaves the whole text highlighted with the selection
        /// brush (a rectangle behind the text) as long as the ComboBox has focus.
        /// Collapse the selection (move the caret to the end) so only the ComboBox background
        /// is visible. The job is posted at Background priority so it runs after the focus
        /// handling (and thus after the SelectAll) triggered by closing the dropdown.
        /// </summary>
        private void CollapseEditableTextBoxSelection()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(CollapseEditableTextBoxSelection, DispatcherPriority.Background);
                return;
            }

            Dispatcher.UIThread.Post(() =>
            {
                var tb = _EditableTextBoxSite2;
                if (tb == null || !tb.IsVisible)
                    return;
                int len = tb.Text?.Length ?? 0;
                tb.SelectionStart = len;
                tb.SelectionEnd = len;
            }, DispatcherPriority.Background);
        }

        /// <summary>
        /// Writes a user-made selection change back to the entity property via the
        /// SelectedItemSource TwoWay binding. Echoes of source-initiated changes are skipped,
        /// and a null selection is not written back while the source still holds a value
        /// (spurious reset of the selection model, e.g. during an ItemsSource refresh),
        /// unless the null selection originates from editing the editable text (e.g. the user
        /// cleared the text with Backspace - matches WPF behaviour).
        /// </summary>
        private void WriteSelectionToSource()
        {
            if (ContextACObject == null || String.IsNullOrEmpty(VBContent) || !_SelectionWriteBackEnabled || !IsSet(SelectedItemSourceProperty))
                return;

            object sourceValue = null;
            try
            {
                sourceValue = ContextACObject.ACUrlCommand(VBContent);
            }
            catch
            {
                return;
            }

            if (Equals(SelectedItem, sourceValue))
                return; // Echo of a source-initiated change

            if (SelectedItem == null && sourceValue != null)
            {
                // While typing in an editable ComboBox, Avalonia's TextChanged clears
                // SelectedItem as soon as the text does not exactly match an item. Only treat
                // this as clearing the value if the text was cleared completely and the bound
                // property allows null (never sever required EF associations).
                bool textCleared = _TextChangeInProgress && string.IsNullOrEmpty(Text);
                ACClassProperty acProperty = _ACTypeInfo as ACClassProperty;
                if (!textCleared || (acProperty != null && !acProperty.IsNullable))
                    return;
            }

            try
            {
                SetValue(SelectedItemSourceProperty, SelectedItem);
            }
            catch (Exception ec)
            {
                string msg = ec.Message;
                if (ec.InnerException != null && ec.InnerException.Message != null)
                    msg += " Inner:" + ec.InnerException.Message;

                if (datamodel.Database.Root != null && datamodel.Database.Root.Messages != null && datamodel.Database.Root.InitState == ACInitState.Initialized)
                    datamodel.Database.Root.Messages.LogException("VBComboBox", "WriteSelectionToSource", msg);
            }
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            // When the ItemsSource changes, Avalonia's SelectingItemsControl resets the
            // selection to null and writes that null back to the source via the TwoWay
            // SelectedItem binding. This would clear the bound model property (e.g.
            // CurrentInvoice.IssuerCompanyPerson) even though the user never changed it.
            // We suppress the write-back during the ItemsSource change so the model keeps
            // its current value. The selection is re-established from the model afterwards.
            if (change.Property == ItemsSourceProperty)
            {
                _SuppressSelectionWriteback = true;
                try
                {
                    base.OnPropertyChanged(change);
                }
                finally
                {
                    _SuppressSelectionWriteback = false;
                }
                // Re-establish the selection from the bound source value once the new items
                // are present. If the item is not contained, it is added to ACAccessComposite
                // first (equivalent to WPF's CompositeCollection handling).
                object sourceValue = GetCurrentSourceValue();
                EnsureSelectedItemInAccessComposite(sourceValue);
                if (!Equals(SelectedItem, sourceValue))
                    SelectedItem = sourceValue;
                return;
            }

            if (change.Property == AccessCompositeListSourceProperty)
            {
                OnAccessCompositeListSourceChanged(change.NewValue as IEnumerable);
            }

            if (change.Property == SelectedItemSourceProperty)
            {
                // The entity property has changed -> mirror it into the selection.
                // If the item is not contained in the truncated query result, add it to
                // ACAccessComposite first so that the selection model accepts it.
                if (!Equals(SelectedItem, change.NewValue))
                {
                    EnsureSelectedItemInAccessComposite(change.NewValue);
                    SelectedItem = change.NewValue;
                }
            }

            if (change.Property == SelectedItemProperty && _SuppressSelectionWriteback)
            {
                // Selection was transiently reset by an ItemsSource change. Still refresh
                // the has-value state (coalesced), so the pseudo classes reflect the final value.
                UpdateHasValueState();
                return;
            }

            if (change.Property == SelectedItemProperty)
            {
                bool previousSelectionPropertyChangeInProgress = _SelectionPropertyChangeInProgress;
                _SelectionPropertyChangeInProgress = true;
                try
                {
                    WriteSelectionToSource();
                    UpdateHasValueState();
                    OnSelectedItemChanged();
                    CollapseEditableTextBoxSelection();
                }
                finally
                {
                    _SelectionPropertyChangeInProgress = previousSelectionPropertyChangeInProgress;
                }
            }
            else if (change.Property == SelectedValueProperty)
            {
                UpdateHasValueState();
            }

            if (change.Property == TextProperty)
            {
                // ComboBox.TextProperty changes run ComboBox.TextChanged, which updates
                // SelectedItem based on the item text match. Mark the text change so that
                // clearing the text (no match -> SelectedItem = null) is written back to the
                // source, unlike spurious selection resets.
                _TextChangeInProgress = true;
                try
                {
                    base.OnPropertyChanged(change);
                }
                finally
                {
                    _TextChangeInProgress = false;
                }
            }
            else
            {
                base.OnPropertyChanged(change);
            }
            if (change.Property == ACCompInitStateProperty)
                InitStateChanged();
            else if (change.Property == BSOACComponentProperty)
            {
                IACBSO newBso = change.NewValue as IACBSO;
                IACBSO oldBso = change.OldValue as IACBSO;
                if (newBso != null)
                    _LastKnownBSOACComponent = newBso;
                else if (oldBso != null)
                    _LastKnownBSOACComponent = oldBso;
                if (change.NewValue == null && change.OldValue != null && !String.IsNullOrEmpty(VBContent))
                {
                    IACBSO bso = change.OldValue as IACBSO;
                    if (bso != null && (bso.InitState == ACInitState.Destructed || bso.InitState == ACInitState.DisposedToPool))
                        DeInitVBControl(bso ?? _LastKnownBSOACComponent);
                }
            }
            else if (change.Property == ACCaptionProperty)
            {
                if (BSOACComponent != null)
                    ACCaptionTrans = this.Root().Environment.TranslateText(BSOACComponent, ACCaption);
                else
                    ACCaptionTrans = ACCaption;
            }
        }

        public IEnumerable<IACObject> ACContentList
        {
            get
            {
                List<IACObject> acContentList = new List<IACObject>();
                ACValueItem acTypedValue = new ACValueItem("", SelectedItem, _ACTypeInfo);
                acContentList.Add(acTypedValue);

                if (!String.IsNullOrEmpty(VBContent))
                {
                    int pos1 = VBContent.LastIndexOf('\\');
                    if (pos1 != -1)
                    {
                        acContentList.Add(ContextACObject.ACUrlCommand(VBContent.Substring(0, pos1)) as IACObject);
                    }
                }

                return acContentList;
            }
        }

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

        public static readonly AttachedProperty<string> VBValidationProperty = ContentPropertyHandler.VBValidationProperty.AddOwner<VBComboBox>();

        public string VBValidation
        {
            get { return GetValue(VBValidationProperty); }
            set { SetValue(VBValidationProperty, value); }
        }

        public void UpdateControlMode()
        {
            // BSO PropertyChanged notifications can arrive on background threads
            // (e.g. via ACDelegateQueue / ApplicationQueue). Avalonia properties
            // may only be set on the UI thread, so marshal if necessary.
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(UpdateControlMode, DispatcherPriority.Normal);
                return;
            }

            IACComponent elementACComponent = ContextACObject as IACComponent;
            if (elementACComponent == null)
                return;
            Global.ControlModesInfo controlModeInfo = elementACComponent.GetControlModes(this);
            Global.ControlModes controlMode = controlModeInfo.Mode;
            if (controlMode != ControlMode)
                ControlMode = controlMode;

            if (controlMode >= Global.ControlModes.Enabled)
                IsTabStop = true;
            else
                IsTabStop = false;

            if (controlMode == Global.ControlModes.Collapsed)
            {
                if (IsVisible)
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
                    if (IsEnabled)
                        IsEnabled = false;
                }
                else
                {
                    if (!IsEnabled)
                        IsEnabled = true;
                }
            }
            RemoteCommandAdornerManager.Instance.VisualizeIfRemoteControlled(this, elementACComponent, false);
        }

        public bool AutoFocus { get; set; }

        IACType _ACTypeInfo = null;

        public ACClassProperty VBContentPropertyInfo
        {
            get { return _ACTypeInfo as ACClassProperty; }
        }

        public static readonly StyledProperty<string> DisabledModesProperty
            = AvaloniaProperty.Register<VBComboBox, string>(nameof(DisabledModes));

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public string DisabledModes
        {
            get { return GetValue(DisabledModesProperty); }
            set { SetValue(DisabledModesProperty, value); }
        }
        #endregion

        public static readonly StyledProperty<Global.ControlModes> RightControlModeProperty
            = AvaloniaProperty.Register<VBComboBox, Global.ControlModes>(nameof(RightControlMode));

        [Category("VBControl")]
        [Bindable(true)]
        [ACPropertyInfo(9999)]
        public Global.ControlModes RightControlMode
        {
            get { return GetValue(RightControlModeProperty); }
            set { SetValue(RightControlModeProperty, value); }
        }

        #region IACObject

        public IACType ACType
        {
            get { return this.ReflectACType(); }
        }

        public object ACUrlCommand(string acUrl, params object[] acParameter)
        {
            return this.ReflectACUrlCommand(acUrl, acParameter);
        }

        public bool IsEnabledACUrlCommand(string acUrl, params Object[] acParameter)
        {
            return this.ReflectIsEnabledACUrlCommand(acUrl, acParameter);
        }

        public IACObject ParentACObject
        {
            get { return Parent as IACObject; }
        }
        #endregion

        #region IACMenuBuilder Member

        public virtual ACMenuItemList GetMenu(string vbContent, string vbControl)
        {
            ACMenuItemList acMenuItemList = new ACMenuItemList();
            AppendMenu(vbContent, vbControl, ref acMenuItemList);
            return acMenuItemList;
        }

        public virtual void AppendMenu(string vbContent, string vbControl, ref ACMenuItemList acMenuItemList)
        {
            VBLogicalTreeHelper.AppendMenu(this, vbContent, vbControl, ref acMenuItemList);
            this.GetDesignManagerMenu(VBContent, ref acMenuItemList);
        }
        #endregion

        #region ACMethod
        /// <summary>
        /// Modifies the content.
        /// </summary>
        [ACMethodInteraction("", "en{'Modify'}de{'Bearbeiten'}", 100, false)]
        public virtual void Modify()
        {
            if (!ACContentList.Any())
                return;

            IACObject firstObject = ACContentList.First();
            if (firstObject == null)
                return;

            if (firstObject is ACValueItem)
                firstObject = (firstObject as ACValueItem).Value as IACObject;

            if (firstObject == null)
                return;

            if (firstObject.ACType == null)
                return;


            ACClass acClass = firstObject.ACType.ValueTypeACClass.ManagingBSO;
            if (acClass == null)
            {
                IACObject firstObjectTmp = firstObject;
                while (firstObjectTmp != null)
                {
                    if (firstObjectTmp.ACType != null && firstObjectTmp.ACType.ValueTypeACClass != null)
                        acClass = firstObjectTmp.ACType.ValueTypeACClass.ManagingBSO;
                    if (acClass != null)
                        break;
                    firstObjectTmp = firstObjectTmp.ParentACObject;
                }
            }
            if (acClass == null)
                return;


            if ((ContextACObject.ACType.ACKind == Global.ACKinds.TACBSO) || (ContextACObject.ACType.ACKind == Global.ACKinds.TACBSOGlobal))
            {
                string filterColumn = firstObject.ACType.ValueTypeACClass.ACFilterColumns.Split(',').First();
                ACValueItem acTypedValue = ACContentList.First() as ACValueItem;

                string acUrl = Const.BusinessobjectsACUrl + ACUrlHelper.Delimiter_Start + acClass.ACIdentifier;

                if (acTypedValue != null && !string.IsNullOrEmpty(filterColumn))
                {
                    IACObject value = acTypedValue.Value as IACObject;
                    ACMethod acMethod = Database.Root.ACType.ACType.ACUrlACTypeSignature(acUrl);
                    acMethod.ParameterValueList["AutoFilter"] = value.ACUrlCommand(filterColumn).ToString();

                    this.Root().RootPageWPF.StartBusinessobject(acUrl, acMethod.ParameterValueList);
                }
                else
                {
                    this.Root().RootPageWPF.StartBusinessobject(acUrl, null);
                }
            }
        }

        /// <summary>
        /// Determines is enabled modify.
        /// </summary>
        /// <returns>Returns true if modify enabled otherwise false.</returns>
        public virtual bool IsEnabledModify()
        {
            if (!ACContentList.Any())
                return false;

            IACObject firstObject = ACContentList.First();
            if (firstObject == null)
                return false;

            if (firstObject is ACValueItem)
                firstObject = (firstObject as ACValueItem).Value as IACObject;

            if (firstObject == null)
                return false;

            if (firstObject.ACType == null)
                return false;

            ACClass acClass = firstObject.ACType.ValueTypeACClass.ManagingBSO;
            if (acClass == null)
                return false;

            if (acClass.GetRight(acClass) != Global.ControlModes.Enabled)
                return false;

            return true;
        }

        /// <summary>
        /// Filters the content.
        /// </summary>
        [ACMethodInteraction("", "en{'Filter'}de{'Filter'}", 101, false)]
        public async void Filter()
        {
            if (ACAccess == null)
                return;
            if (await ACAccess.ShowACQueryDialog())
            {
                NavSearchOnACAccess(true);
            }
        }

        /// <summary>
        /// Determines is enabled filter.
        /// </summary>
        /// <returns>Returns true if filter enabled, otherwise false.</returns>
        public bool IsEnabledFilter()
        {
            return ACAccess != null && BSOACComponent != null;
        }

        private bool NavSearchOnACAccess(bool refreshAccessComposite = false)
        {
            if (ACAccess == null)
                return false;
            bool navSearchExecuted = false;
            try
            {
                IACBSO acComponent = ContextACObject as IACBSO;
                if (acComponent == null)
                    acComponent = BSOACComponent;
                if (acComponent != null)
                    navSearchExecuted = acComponent.ExecuteNavSearch(ACAccess);
                if (!navSearchExecuted)
                    navSearchExecuted = ACAccess.NavSearch();
                // A successful NavSearch replaces ACAccess.NavObjectList and raises PropertyChanged
                // for it. The binding to AccessCompositeListSourceProperty refreshes ACAccessComposite
                // automatically, so no explicit refresh is needed here.
            }
            catch (Exception e)
            {
                Database.Root.Messages.LogException("VBComboBox", "NavSearchOnACAccess", e.Message);
            }
            return navSearchExecuted;
        }

        #endregion

        #region IACObject Member

        public string GetACUrl(IACObject rootACObject = null)
        {
            return ACIdentifier;
        }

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
