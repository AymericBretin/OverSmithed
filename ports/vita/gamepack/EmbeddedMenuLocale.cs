using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class EmbeddedMenuLocale
{
    private const string DisplayName = "\ud55c\uad6d\uc5b4";
    private static readonly string[,] Strings = new string[,]
    {
        { "menu.playLocal", "\ub85c\uceec \ud50c\ub808\uc774" },
        { "menu.host", "\uc628\ub77c\uc778 \ubc29 \ub9cc\ub4e4\uae30" },
        { "menu.joinWithCode", "\ucf54\ub4dc\ub85c \ucc38\uac00" },
        { "settings.title", "\uc124\uc815" },
        { "menu.credits", "\uc81c\uc791\uc9c4" },
        { "menu.quit", "\uac8c\uc784 \uc885\ub8cc" },
        { "menu.joinTitle", "\uac8c\uc784 \ucc38\uac00" },
        { "menu.joinHint", "\ud638\uc2a4\ud2b8\uc758 \ub85c\ube44\uc5d0 \ud45c\uc2dc\ub41c \ubc29 \ucf54\ub4dc\ub97c \uc785\ub825\ud558\uc138\uc694." },
        { "menu.gameCode", "\ubc29 \ucf54\ub4dc" },
        { "menu.join", "\ucc38\uac00" },
        { "common.back", "\ub4a4\ub85c" },
        { "menu.team", "\uac1c\ubc1c\ud300" },
        { "menu.models", "3D \ubaa8\ub378" },
        { "menu.fonts", "\uae00\uaf34" },
        { "settings.music", "\ubc30\uacbd\uc74c" },
        { "settings.effects", "\ud6a8\uacfc\uc74c" },
        { "settings.display", "\ud654\uba74 \ubaa8\ub4dc" },
        { "settings.resolution", "\ud574\uc0c1\ub3c4" },
        { "settings.controls", "\uc870\uc791" },
        { "settings.changeKeys", "\ud0a4 \uc124\uc815" },
        { "settings.reset", "\uae30\ubcf8\uac12\uc73c\ub85c \ubcf5\uc6d0" },
        { "settings.language", "\uc5b8\uc5b4" },
        { "settings.fullscreen", "\uc804\uccb4 \ud654\uba74" },
        { "settings.windowed", "\ucc3d \ubaa8\ub4dc" },
        { "menu.status.starting", "\uc2dc\uc791\ud558\ub294 \uc911\u2026" },
        { "menu.status.localFailed", "\ub85c\uceec \uac8c\uc784\uc744 \uc2dc\uc791\ud560 \uc218 \uc5c6\uc2b5\ub2c8\ub2e4." },
        { "menu.status.hosting", "\uc628\ub77c\uc778 \ubc29\uc744 \ub9cc\ub4dc\ub294 \uc911\u2026" },
        { "menu.status.joining", "\uac8c\uc784\uc5d0 \ucc38\uac00\ud558\ub294 \uc911\u2026" },
        { "menu.status.alreadyRunning", "\uc774\ubbf8 \uac8c\uc784\uc774 \uc2e4\ud589 \uc911\uc785\ub2c8\ub2e4." },
        { "menu.status.hostFailed", "\uc628\ub77c\uc778 \ubc29\uc744 \ub9cc\ub4e4 \uc218 \uc5c6\uc2b5\ub2c8\ub2e4. \uc5f0\uacb0 \uc0c1\ud0dc\ub97c \ud655\uc778\ud558\uc138\uc694." },
        { "menu.status.enterCode", "\ucc38\uac00 \ucf54\ub4dc\ub97c \uc785\ub825\ud558\uc138\uc694." },
        { "menu.status.noGame", "\uc774 \ucf54\ub4dc\ub85c \ucc38\uac00\ud560 \uc218 \uc788\ub294 \ubc29\uc744 \ucc3e\uc9c0 \ubabb\ud588\uc2b5\ub2c8\ub2e4." },
        { "menu.status.joinFailed", "\ucc38\uac00\ud560 \uc218 \uc5c6\uc2b5\ub2c8\ub2e4. \ubc29\uc774 \uac00\ub4dd \ucc3c\uac70\ub098 \uac8c\uc784\uc774 \uc774\ubbf8 \uc2dc\uc791\ub418\uc5c8\uac70\ub098 \ucf54\ub4dc\uac00 \uc62c\ubc14\ub974\uc9c0 \uc54a\uc2b5\ub2c8\ub2e4." },
        { "menu.status.hostClosed", "\ud638\uc2a4\ud2b8\uac00 \uac8c\uc784\uc744 \uc885\ub8cc\ud588\uc2b5\ub2c8\ub2e4." },
        { "menu.status.connectionLost", "\ud638\uc2a4\ud2b8\uc640\uc758 \uc5f0\uacb0\uc774 \ub04a\uc5b4\uc84c\uc2b5\ub2c8\ub2e4." },
        { "menu.status.networkStopped", "\ub124\ud2b8\uc6cc\ud06c \uc5f0\uacb0\uc774 \uc885\ub8cc\ub418\uc5c8\uc2b5\ub2c8\ub2e4." },
        { "menu.status.alreadyStarted", "\uc774\ubbf8 \uc2dc\uc791\ub41c \uac8c\uc784\uc785\ub2c8\ub2e4." },
        { "menu.status.full", "\ubc29\uc774 \uac00\ub4dd \ucc3c\uc2b5\ub2c8\ub2e4." },
        { "lobby.code.title", "\ubc29 \ucf54\ub4dc" },
        { "lobby.controls.title", "\uc870\uc791\ubc95" },
        { "lobby.close", "\ubc29 \ub2eb\uae30" },
        { "lobby.leave", "\ub098\uac00\uae30" },
        { "lobby.code.copied", "\ubcf5\uc0ac\ub428!" },
        { "lobby.code.copy", "\ubcf5\uc0ac" },
        { "lobby.start.wait", "\ud638\uc2a4\ud2b8\uac00 \uc2dc\uc791\ud558\uae30\ub97c \uae30\ub2e4\ub9ac\ub294 \uc911\u2026" },
        { "lobby.start.join", "\ucc38\uac00\ud574\uc11c \ud568\uaed8 \ud50c\ub808\uc774\ud558\uc138\uc694!" },
        { "lobby.start.hold", "<color=#B8801F>{0}</color> \uae38\uac8c \ub20c\ub7ec \uc2dc\uc791" },
        { "lobby.start.leader", "\uac8c\uc784\uc744 \uc2dc\uc791\ud560 \ud50c\ub808\uc774\uc5b4: {0}" },
        { "lobby.controls.join", "\ucc38\uac00" },
        { "lobby.controls.skin", "\uc678\ud615" },
        { "lobby.controls.stick", "\uc2a4\ud2f1" },
        { "lobby.controls.pad", "\uac8c\uc784\ud328\ub4dc" },
        { "lobby.controls.arrows", "\ubc29\ud5a5\ud0a4" },
        { "lobby.start.failed", "\uac8c\uc784\uc744 \uc2dc\uc791\ud558\uc9c0 \ubabb\ud588\uc5b4\uc694." },
        { "lobby.notice.left", "\ud50c\ub808\uc774\uc5b4 {0} \ud1f4\uc7a5" },
        { "lobby.notice.onePerDevice", "\uc628\ub77c\uc778\uc5d0\uc11c\ub294 \ucef4\ud4e8\ud130 \ud55c \ub300\ub2f9 \ud55c \uba85\ub9cc \ucc38\uac00\ud560 \uc218 \uc788\uc5b4\uc694." },
        { "lobby.notice.started", "\uc774\ubbf8 \uc2dc\uc791\ud55c \uac8c\uc784\uc774\uc5d0\uc694." },
        { "lobby.notice.full", "\uc774 \ubc29\uc740 \ub9cc\uc6d0\uc774\uc5d0\uc694. (\uc815\uc6d0: {0}\uba85)" },
        { "lobby.spot.wait", "\ucc38\uac00 \ub300\uae30 \uc911" },
        { "lobby.spot.join", "\ub20c\ub7ec\uc11c \ucc38\uac00" },
        { "story.intro.master", "\uc624\ub7ab\ub3d9\uc548 \ub299\uc740 \ub300\uc7a5\uc7a5\uc774\ub294 \uc774 \ub098\ub77c\uc5d0\uc11c \uc73c\ub738\uac00\ub294 \ub300\uc7a5\uac04\uc744 \uafb8\ub824 \uc654\uc2b5\ub2c8\ub2e4." },
        { "story.intro.departure", "\uc5b4\ub290 \ub0a0 \ubc24, \uadf8\ub294 \ud3b8\uc9c0 \ud55c \uc7a5\uc744 \ub0a8\uae30\uace0 \ud654\ub355\uc758 \ubd88\uc744 \uaed0\uc2b5\ub2c8\ub2e4. \uadf8\ub9ac\uace0 \ub9d0\uc5c6\uc774 \ub5a0\ub0ac\uc2b5\ub2c8\ub2e4." },
        { "story.intro.apprentice", "\uc2a4\uc2b9\ub2d8? \uc2a4\uc2b9\ub2d8! \ud654\ub355\uc774 \ub2e4 \uc2dd\uc5c8\uc5b4\uc694\u2026" },
        { "story.intro.letter", "\u201c\uc81c\uc790\ub4e4\uc544, \ud654\ub355\uc758 \ubd88\uc744 \uaebc\ub728\ub9ac\uc9c0 \ub9d0\uac70\ub77c. \ub9c8\uc744 \ub300\uc7a5\uac04\uc744 \ud558\ub098\uc529 \ucc3e\uc544\uac00 \uc0ac\ub78c\ub4e4\uc744 \uc704\ud574 \uc1e0\ub97c \ub450\ub4dc\ub824\ub77c. \uae30\ub2e4\ub9ac\uace0 \uc788\uc73c\ub9c8. \ub098\ub97c \ucc3e\uc544\uc624\ub108\ub77c.\u201d" },
        { "story.intro.search", "\uadf8\ub798\uc11c \uc81c\uc790\ub4e4\uc740 \uc2a4\uc2b9\ub2d8\uc758 \ub9dd\uce58\ub97c \ucc59\uaca8 \uc8fc\ubcc0 \ub9c8\uc744\uc744 \ucc3e\uc544 \ub098\uc130\uc2b5\ub2c8\ub2e4. \uccab \ubaa9\uc801\uc9c0\ub294 \uac00\uc7a5 \uac00\uae4c\uc6b4 \ub9c8\uc744\uc785\ub2c8\ub2e4!" },
        { "story.intro.letterSpeaker", "\ubaa8\ub8e8 \uc704\uc758 \ud3b8\uc9c0" },
        { "story.hint.next", "{0}  \ub2e4\uc74c" },
        { "story.hint.skip", "{0}  \uac74\ub108\ub6f0\uae30" },
        { "story.hint.hostNext", "\ubc29\uc7a5\uc774 \ub2e4\uc74c \uc7a5\uba74\uc73c\ub85c \ub118\uae38 \uc218 \uc788\uc2b5\ub2c8\ub2e4" },
        { "story.hint.hostSkip", "\ubc29\uc7a5\uc774 \uc774\uc57c\uae30\ub97c \uac74\ub108\ub6f8 \uc218 \uc788\uc2b5\ub2c8\ub2e4" },
        { "loading.title.joining", "\uac8c\uc784\uc5d0 \ucc38\uac00\ud558\ub294 \uc911" },
        { "loading.status", "\ubd88\ub7ec\uc624\ub294 \uc911" },
        { "loading.tip.label", "\ub3c4\uc6c0\ub9d0" },
        { "map.hint.walk", "\uc2a4\ud14c\uc774\uc9c0\ub85c \uc774\ub3d9\ud558\uc138\uc694" },
        { "map.hint.hostWalk", "\ubc29\uc7a5\uc774 \uc2a4\ud14c\uc774\uc9c0\ub85c \uc774\ub3d9 \uc911\u2026" },
        { "map.hint.soon", "\uc900\ube44 \uc911" },
        { "map.hint.locked", "\uc7a0\uae40: {0}\ub2e8\uacc4\ub97c \uba3c\uc800 \uc644\ub8cc\ud558\uc138\uc694" },
        { "map.hint.play", "{0} \ud0a4\ub97c \ub20c\ub7ec \uc2dc\uc791" },
        { "map.hint.hostPlay", "\ubc29\uc7a5\uc774 \uc2a4\ud14c\uc774\uc9c0\ub97c \uc2dc\uc791\ud569\ub2c8\ub2e4" },
        { "map.best", "\ucd5c\uace0 \uae30\ub85d" },
        { "loading.title.lobby", "\ub85c\ube44" },
        { "loading.title.map", "\uc6d4\ub4dc\ub9f5" },
        { "loading.title.village", "\ub9c8\uc744" },
        { "loading.title.story", "\uc624\ub798\ub41c \ub300\uc7a5\uac04" },
        { "loading.title.forest", "\uc232" },
        { "loading.title.islands", "\ud558\ub298\uc12c" },
        { "loading.title.castle", "\uc131\uc758 \ub300\uc7a5\uac04" },
        { "loading.tip.throw", "\ud300\uc6d0\uc5d0\uac8c \uc544\uc774\ud15c\uc744 \ub358\uc838 \uc2dc\uac04\uc744 \uc544\ub07c\uc138\uc694!" },
        { "loading.tip.timer", "\ub0a8\uc740 \uc2dc\uac04\uc744 \ud655\uc778\ud558\uc138\uc694. \uc190\ub2d8\uc740 \uae30\ub2e4\ub824 \uc8fc\uc9c0 \uc54a\uc544\uc694." },
        { "loading.tip.fall", "\ub9f5 \ubc16\uc73c\ub85c \ub5a8\uc5b4\uc838\ub3c4 \uc7a0\uc2dc \ud6c4 \ub3cc\uc544\uc635\ub2c8\ub2e4." },
        { "loading.tip.roles", "\ud300\uc6d0\uacfc \uc5ed\ud560\uc744 \ub098\ub220 \ubcf4\uc138\uc694. \ub204\uac00 \ub9cc\ub4e4\uace0, \ub204\uac00 \ubc30\ub2ec\ud560\uae4c\uc694?" },
        { "loading.tip.catch", "\uc190\uc774 \ube44\uc5b4 \uc788\uc73c\uba74 \ub358\uc9c4 \uc544\uc774\ud15c\uc744 \ubc1b\uc744 \uc218 \uc788\uc5b4\uc694." },
        { "map.level.village", "\ub9c8\uc744" },
        { "map.level.forest", "\uc232" },
        { "map.level.islands", "\ud558\ub298\uc12c" },
        { "map.level.castle", "\uc131\uc758 \ub300\uc7a5\uac04" },
        { "pause.title", "\uc77c\uc2dc\uc815\uc9c0" },
        { "pause.resume", "\uacc4\uc18d\ud558\uae30" },
        { "pause.map", "\uc6d4\ub4dc\ub9f5\uc73c\ub85c" },
        { "pause.quitMenu", "\uba54\uc778 \uba54\ub274\ub85c" },
        { "pause.quitTitle", "\uba54\uc778 \uba54\ub274\ub85c \ub3cc\uc544\uac08\uae4c\uc694?" },
        { "pause.quit", "\ub098\uac00\uae30" },
        { "pause.cancel", "\ucde8\uc18c" },
        { "pause.onlineNote", "\uc628\ub77c\uc778\uc5d0\uc11c\ub294 \uac8c\uc784\uc774 \uacc4\uc18d \uc9c4\ud589\ub429\ub2c8\ub2e4." },
        { "pause.confirm.level", "\uc774 \ub808\ubca8\uc758 \uc9c4\ud589 \uc0c1\ud669\uc774 \uc0ac\ub77c\uc9d1\ub2c8\ub2e4." },
        { "pause.confirm.map", "\uba54\uc778 \uba54\ub274\ub85c \ub3cc\uc544\uac11\ub2c8\ub2e4." },
        { "pause.confirm.host", "\ubaa8\ub4e0 \ud50c\ub808\uc774\uc5b4\uc758 \uac8c\uc784\uc774 \uc885\ub8cc\ub429\ub2c8\ub2e4." },
        { "pause.confirm.guest", "\uc628\ub77c\uc778 \uac8c\uc784\uc5d0\uc11c \ub098\uac11\ub2c8\ub2e4." },
        { "controls.title", "\uc870\uc791 \uc124\uc815" },
        { "controls.move", "\uc774\ub3d9" },
        { "controls.actions", "\ub3d9\uc791" },
        { "controls.up", "\uc704" },
        { "controls.down", "\uc544\ub798" },
        { "controls.left", "\uc67c\ucabd" },
        { "controls.right", "\uc624\ub978\ucabd" },
        { "controls.interact", "\uc0c1\ud638\uc791\uc6a9" },
        { "controls.use", "\uc0ac\uc6a9" },
        { "controls.throw", "\ub358\uc9c0\uae30" },
        { "controls.dash", "\uc9c8\uc8fc" },
        { "controls.leave", "\ub85c\ube44 \ub098\uac00\uae30" },
        { "controls.back", "\ub4a4\ub85c" },
        { "controls.reset", "\uae30\ubcf8\uac12 \ubcf5\uc6d0" },
        { "controls.gamepadMove", "\uc67c\ucabd \uc2a4\ud2f1\n\ub610\ub294 \ubc29\ud5a5 \ud328\ub4dc" },
        { "controls.waitButton", "\ubc84\ud2bc\uc744 \ub204\ub974\uc138\uc694\u2026" },
        { "controls.waitKey", "\ud0a4\ub97c \ub204\ub974\uc138\uc694\u2026" },
        { "controls.moveDirection", "\uc774\ub3d9: {0}" },
        { "controls.conflict", "{0}: {1}" },
        { "results.shiftOver", "\uc791\uc5c5 \uc885\ub8cc!" },
        { "results.waitForHost", "\ubc29\uc7a5\uc774 \uc6d4\ub4dc\ub9f5\uc73c\ub85c \uc774\ub3d9\ud560 \ub54c\uae4c\uc9c0 \uae30\ub2e4\ub824 \uc8fc\uc138\uc694." },
        { "shift.go", "\uc2dc\uc791!" },
        { "shift.timeUp", "\uc2dc\uac04 \uc885\ub8cc!" },
        { "lobby.skin.barbarian", "\uc804\uc0ac" },
        { "lobby.skin.knight", "\uae30\uc0ac" },
        { "lobby.skin.mage", "\ub9c8\ubc95\uc0ac" },
        { "lobby.skin.ranger", "\uad81\uc218" },
        { "lobby.skin.rogue", "\ub3c4\uc801" },
        { "menu.codePlaceholder", "\ucf54\ub4dc \uc785\ub825\u2026" },
    };

    public static int Run(ModuleDefinition module, List<string> log, List<string> errors)
    {
        var language = module.GetType("OverSmithed.UI.MenuLanguage");
        var ensure = language.Methods.Single(method => method.Name == "EnsureLoaded");
        var calls = ensure.Body.Instructions.Where(IsLocaleRead).ToArray();
        if (calls.Length != 1)
        {
            errors.Add("The original MenuLanguage JSON loading site has changed.");
            return 0;
        }

        var file = language.NestedTypes.Single(type => type.Name == "LocaleFile");
        var translation = language.NestedTypes.Single(type => type.Name == "Translation");
        var decode = new MethodDefinition("LoadVitaMenuLocale", MethodAttributes.Static | MethodAttributes.Private, file);
        decode.Parameters.Add(new ParameterDefinition("resourceText", ParameterAttributes.None, module.TypeSystem.String));
        language.Methods.Add(decode);

        var il = decode.Body.GetILProcessor();
        il.Emit(OpCodes.Newobj, Constructor(file));
        StoreText(il, file, "code", "ko");
        StoreText(il, file, "displayName", DisplayName);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldc_I4, Strings.GetLength(0));
        il.Emit(OpCodes.Newarr, translation);
        var createTranslation = Constructor(translation);
        for (var index = 0; index < Strings.GetLength(0); ++index)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Newobj, createTranslation);
            StoreText(il, translation, "key", Strings[index, 0]);
            StoreText(il, translation, "text", Strings[index, 1]);
            il.Emit(OpCodes.Stelem_Ref);
        }
        il.Emit(OpCodes.Stfld, file.Fields.Single(field => field.Name == "strings"));
        il.Emit(OpCodes.Ret);
        calls[0].Operand = decode;
        log.Add("Embedded the original Korean menu locale without changing the language dropdown, English fallbacks or PlayerPrefs.");
        return 1;
    }

    private static bool IsLocaleRead(Instruction instruction)
    {
        var target = instruction.Operand as GenericInstanceMethod;
        return instruction.OpCode == OpCodes.Call && target != null &&
            target.DeclaringType.FullName == "UnityEngine.JsonUtility" && target.Name == "FromJson" &&
            target.Parameters.Count == 1 && target.Parameters[0].ParameterType.FullName == "System.String" &&
            target.GenericArguments[0].FullName == "OverSmithed.UI.MenuLanguage/LocaleFile";
    }

    private static MethodDefinition Constructor(TypeDefinition type)
    {
        return type.Methods.Single(method => method.IsConstructor && !method.IsStatic && !method.HasParameters);
    }

    private static void StoreText(ILProcessor il, TypeDefinition type, string name, string text)
    {
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldstr, text);
        il.Emit(OpCodes.Stfld, type.Fields.Single(field => field.Name == name));
    }
}
