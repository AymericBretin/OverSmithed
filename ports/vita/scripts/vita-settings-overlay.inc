namespace {

constexpr char kPerformanceRow[] = "PerformanceRow";
constexpr char kDiagnosticLoggingRow[] = "DiagnosticLoggingRow";
constexpr char kPerformancePref[] = "settings.performanceDisplay";
constexpr char kDiagnosticLoggingPref[] = "settings.diagnosticLogging";

Dn2CppString* vita_settings_string(const char* text) {
    return dn2cpp_string_from_utf8(text, __builtin_strlen(text));
}

void vita_settings_save(const char* preference, int value) {
    PlayerPrefs_SetInt_m3344850561653274630(vita_settings_string(preference), value);
    const auto save = dn2cpp_radical_resolve_icall("UnityEngine.PlayerPrefs::Save()");
    if (save) reinterpret_cast<void (*)()>(save)();
}

void vita_performance_select(Dn2CppObject*, int32_t mode) {
    if (mode < 0 || mode > 2) return;
    vita_settings_save(kPerformancePref, mode);
    radical::player::set_perf_hud_mode(mode);
}

void vita_diagnostic_logging_select(Dn2CppObject*, int32_t mode) {
    if (mode != 0 && mode != 1) return;
    vita_settings_save(kDiagnosticLoggingPref, mode);
    radical::player::set_diagnostic_logging(mode == 1);
}

t_UnityEngine_Transform* vita_language_row(t_OverSmithed_UI_SettingsScreen* settings) {
    auto* label = Component_get_transform_m12536023309643276351(settings->f__languageLabel);
    return Transform_get_parent_m4809691661470790379(label);
}

t_UnityEngine_Transform* vita_settings_row(t_OverSmithed_UI_SettingsScreen* settings, const char* name) {
    auto* parent = Transform_get_parent_m4809691661470790379(vita_language_row(settings));
    return Transform_Find_m16266168620170018529(parent, vita_settings_string(name));
}

t_TMPro_TMP_Dropdown* vita_row_dropdown(t_UnityEngine_Transform* row) {
    if (!row) return nullptr;
    auto* type = reinterpret_cast<t_System_Type*>(dn2cpp_get_type_from_handle(&ti_TMPro_TMP_Dropdown));
    const int children = Transform_get_childCount_m16897982086434394120(row);
    for (int i = 0; i < children; ++i) {
        auto* child = Transform_GetChild_m15617180782276393168(row, i);
        if (auto* dropdown = Component_GetComponent_m16944509684237001321(child, type)) {
            return static_cast<t_TMPro_TMP_Dropdown*>(dropdown);
        }
    }
    return nullptr;
}

t_TMPro_TMP_Dropdown* vita_settings_clone_dropdown(
    t_UnityEngine_Transform* language, const char* name, int index,
    void (*set_index)(intptr_t, int32_t), void (*select)(Dn2CppObject*, int32_t)) {
    auto* parent = Transform_get_parent_m4809691661470790379(language);
    auto* source = Component_get_gameObject_m16941551997957681406(language);
    auto* copy = Object_Instantiate_TisGameObject_m7220889114814692445(source, parent, 0);
    Object_set_name_m1310909376133461598(copy, vita_settings_string(name));
    auto* copy_transform = GameObject_get_transform_m970964673793641986(copy);
    set_index(copy_transform->f_m_CachedPtr, index);

    auto* dropdown = vita_row_dropdown(copy_transform);
    if (!dropdown) return nullptr;
    auto* listener = static_cast<t_UnityEngine_Events_UnityAction__CnInt32*>(
        dn2cpp_alloc(sizeof(t_UnityEngine_Events_UnityAction__CnInt32)));
    static const Dn2CppDelegateMethodIdentity identity{};
    listener->type = &ti_UnityEngine_Events_UnityAction_Int32;
    listener->f_method = reinterpret_cast<void*>(select);
    listener->f_identity = &identity;
    UnityEvent_1_AddListener_m16347662471108721823(
        static_cast<t_UnityEngine_Events_UnityEvent__CnInt32*>(
            TMP_Dropdown_get_onValueChanged_m8574711783529034954(dropdown)), listener);
    return dropdown;
}

void vita_settings_insert_rows(t_OverSmithed_UI_SettingsScreen* settings) {
    auto* language = vita_language_row(settings);
    const auto get_index = dn2cpp_radical_resolve_icall("UnityEngine.Transform::GetSiblingIndex_Injected(System.IntPtr)");
    const auto set_index = reinterpret_cast<void (*)(intptr_t, int32_t)>(
        dn2cpp_radical_resolve_icall("UnityEngine.Transform::SetSiblingIndex_Injected(System.IntPtr,System.Int32)"));
    if (!language || !get_index || !set_index) return;
    const int after_language = reinterpret_cast<int32_t (*)(intptr_t)>(get_index)(language->f_m_CachedPtr) + 1;
    auto* performance = vita_settings_clone_dropdown(language, kPerformanceRow, after_language,
                                                     set_index, vita_performance_select);
    auto* logging = vita_settings_clone_dropdown(language, kDiagnosticLoggingRow, after_language + 1,
                                                 set_index, vita_diagnostic_logging_select);
    if (!performance || !logging) return;

    t_UnityEngine_UI_Selectable* controls[] = {
        settings->f__languageDropdown, performance, logging, settings->f__controlsButton};
    constexpr int control_count = sizeof(controls) / sizeof(controls[0]);
    for (int i = 0; i < control_count; ++i) {
        auto nav = Selectable_get_navigation_m8685941949344484013(controls[i]);
        nav.f_m_Mode = 4;  // Unity Navigation.Mode.Explicit
        if (i > 0) nav.f_m_SelectOnUp = controls[i - 1];
        if (i < control_count - 1) nav.f_m_SelectOnDown = controls[i + 1];
        Selectable_set_navigation_m8684945791809514072(controls[i], nav);
    }
}

bool vita_settings_dropdown_expanded(t_OverSmithed_UI_SettingsScreen* settings) {
    auto* performance = vita_row_dropdown(vita_settings_row(settings, kPerformanceRow));
    auto* logging = vita_row_dropdown(vita_settings_row(settings, kDiagnosticLoggingRow));
    return (performance && TMP_Dropdown_get_IsExpanded_m9200891352211592731(performance)) ||
           (logging && TMP_Dropdown_get_IsExpanded_m9200891352211592731(logging));
}

void vita_settings_refresh_row(t_OverSmithed_UI_SettingsScreen* settings, const char* row_name,
                               const char* title, const char* preference,
                               const char* const* options, int option_count) {
    auto* row = vita_settings_row(settings, row_name);
    auto* dropdown = vita_row_dropdown(row);
    if (!dropdown) return;
    auto* label_object = Component_get_gameObject_m16941551997957681406(
        Transform_GetChild_m15617180782276393168(row, 0));
    auto* label = GameObject_GetComponentInChildren_TisTMP_Text_m13155475879069805878(label_object, 1);
    if (label) {
        auto set_text = reinterpret_cast<void (*)(t_TMPro_TMP_Text*, Dn2CppString*)>(label->type->vtable[53]);
        set_text(label, vita_settings_string(title));
    }
    auto* labels = static_cast<t_System_Collections_Generic_List__CnRef*>(
        dn2cpp_alloc(sizeof(t_System_Collections_Generic_List__CnRef)));
    labels->type = &ti_System_Collections_Generic_List_String;
    List_1__ctor_m7340355555070972448(labels);
    for (int i = 0; i < option_count; ++i) {
        List_1_Add_m5383698746877680439(labels, vita_settings_string(options[i]));
    }
    TMP_Dropdown_ClearOptions_m7268008184438748339(dropdown);
    TMP_Dropdown_AddOptions_m9207503815142329110(dropdown, labels);
    const int mode = PlayerPrefs_GetInt_m3345837923095218883(vita_settings_string(preference), 0);
    TMP_Dropdown_SetValueWithoutNotify_m8569073487900704296(dropdown, mode >= 0 && mode < option_count ? mode : 0);
}

void vita_settings_refresh_rows(t_OverSmithed_UI_SettingsScreen* settings) {
    const bool korean = MenuLanguage_get_SelectedIndex_m6925846606014340366() == 1;
    const char* performance[] = {korean ? "끔" : "Off", korean ? "FPS만" : "FPS only", korean ? "상세" : "Detailed"};
    const char* logging[] = {korean ? "사용 안 함" : "Off", korean ? "사용" : "On"};
    vita_settings_refresh_row(settings, kPerformanceRow, korean ? "성능 표시" : "Performance",
                              kPerformancePref, performance, 3);
    vita_settings_refresh_row(settings, kDiagnosticLoggingRow, korean ? "진단 로그" : "Diagnostic Logs",
                              kDiagnosticLoggingPref, logging, 2);
}

}  // namespace
