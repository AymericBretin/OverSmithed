"""Apply the Vita settings overlay to the frozen r11 generated shards."""

from pathlib import Path
import sys


def apply_once(source, old, new):
    if source.count(old) != 1:
        raise ValueError(f"Unexpected r11 source: {old!r}")
    return source.replace(old, new, 1)


def edit_method(source, signature, edit):
    start = source.index(signature)
    end = source.index("\n}\n", start) + 2
    return source[:start] + edit(source[start:end]) + source[end:]


def at_entry(source, signature, lines):
    return edit_method(source, signature, lambda body: body.replace("\n{\n", "\n{\n" + lines, 1))


def before_return(source, signature, lines):
    return edit_method(source, signature, lambda body: apply_once(body, "    return;\n}", lines + "    return;\n}"))


def settings(source):
    source = '#include "player/diagnostic_logging.h"\n#include "player/perf_hud.h"\n' + source
    marker = "// OverSmithed.UI.SettingsScreen::get_IsDropdownOpen"
    helpers = Path(__file__).with_name("vita-settings-overlay.inc").read_text(encoding="utf-8")
    source = apply_once(source, marker, helpers + "\n" + marker)
    source = at_entry(source, "void SettingsScreen_Awake_m", "    vita_settings_insert_rows(a0);\n")
    source = at_entry(source, "int32_t SettingsScreen_get_IsDropdownOpen_m",
                      "    if (vita_settings_dropdown_expanded(a0)) return 1;\n")
    source = before_return(source, "void SettingsScreen_RefreshLanguage_m", "    vita_settings_refresh_rows(a0);\n")
    source = before_return(source, "void SettingsScreen_Refresh_m", "    vita_settings_refresh_rows(a0);\n")
    # Keep the authored fullscreen row and only offer the Vita's supported mode.
    def remove_windowed(body):
        start = body.index("    t18 = str_356;")
        end = body.index("    TMP_Dropdown_AddOptions", start)
        return body[:start] + body[end:]

    return edit_method(source, "void SettingsScreen_RefreshLanguage_m", remove_windowed)


def device_preferences(source):
    source = '''#include "player/diagnostic_logging.h"
#include "player/perf_hud.h"

extern "C" const char* radical_vita_diagnostic_product() { return "OverSmithed"; }

''' + source
    def ensure_loaded(body):
        start = body.index("    t10 = str_354;")
        end = body.index("    return;", start)
        return body[:start] + """    sf_OverSmithed_Core_GameSettings__fullscreen = true;
    sf_OverSmithed_Core_GameSettings__resolution = GameSettings_NativeResolution_m11102633197208605109();
    const char pref[] = "settings.performanceDisplay";
    const auto mode = PlayerPrefs_GetInt_m3345837923095218883(dn2cpp_string_from_utf8(pref, sizeof(pref) - 1), 0);
    radical::player::set_perf_hud_mode(mode);
    const char logging_pref[] = "settings.diagnosticLogging";
    const auto logging = PlayerPrefs_GetInt_m3345837923095218883(
        dn2cpp_string_from_utf8(logging_pref, sizeof(logging_pref) - 1), 0);
    radical::player::set_diagnostic_logging(logging == 1);
""" + body[end:]

    source = edit_method(source, "void GameSettings_EnsureLoaded_m", ensure_loaded)
    return edit_method(source, "void GameSettings_ResetToDefaults_m", lambda body: apply_once(
        body, "    GameSettings_SaveAndApplyDisplay_m11095866802649919190();", """    const char pref[] = "settings.performanceDisplay";
    PlayerPrefs_SetInt_m3344850561653274630(dn2cpp_string_from_utf8(pref, sizeof(pref) - 1), 0);
    radical::player::set_perf_hud_mode(0);
    const char logging_pref[] = "settings.diagnosticLogging";
    PlayerPrefs_SetInt_m3344850561653274630(
        dn2cpp_string_from_utf8(logging_pref, sizeof(logging_pref) - 1), 0);
    radical::player::set_diagnostic_logging(false);
    GameSettings_SaveAndApplyDisplay_m11095866802649919190();"""))


def dropdowns(source):
    marker = "// TMPro.TMP_Dropdown::Show"
    helper = """// Instantiation out of the canvas converts a child to world scale/position. TMP then
// reparents it with worldPositionStays=false and needs the source layout coordinates.
static void vita_restore_dropdown_rect(t_UnityEngine_RectTransform* copy, t_UnityEngine_RectTransform* source) {
    Transform_set_localRotation_m1691717477733533663(copy, Transform_get_localRotation_m1692691645035939384(source));
    Transform_set_localScale_m4808704300028846126(copy, Transform_get_localScale_m4811521248819755033(source));
    RectTransform_set_anchoredPosition_m16966606153585542878(copy, RectTransform_get_anchoredPosition_m16967593515027487131(source));
}

"""
    source = apply_once(source, marker, helper + marker)
    source = apply_once(source, "    t79 = a0;\n    t80 = ((t_TMPro_TMP_Dropdown*)dn2cpp_null_check(t79))->f_m_Dropdown;",
                        "    vita_restore_dropdown_rect(t73, t75);\n    t79 = a0;\n    t80 = ((t_TMPro_TMP_Dropdown*)dn2cpp_null_check(t79))->f_m_Dropdown;")
    return apply_once(source, "    t9 = loc0;\n    t10 = Component_get_gameObject_m16941551997957681406(dn2cpp_null_check(((t_UnityEngine_Component*)t9)));",
                      "    vita_restore_dropdown_rect(t4, t6);\n    t9 = loc0;\n    t10 = Component_get_gameObject_m16941551997957681406(dn2cpp_null_check(((t_UnityEngine_Component*)t9)));")


if __name__ == "__main__":
    reference, target = map(Path, sys.argv[1:3])
    transforms = {7: settings, 11: device_preferences, 60: dropdowns}
    sources = {target / f"generated_b{bucket}.cpp": transform((reference / f"generated_b{bucket}.cpp").read_text(encoding="utf-8"))
               for bucket, transform in transforms.items()}
    for path, content in sources.items():
        if path.read_text(encoding="utf-8") != content:
            path.write_text(content, encoding="utf-8")
