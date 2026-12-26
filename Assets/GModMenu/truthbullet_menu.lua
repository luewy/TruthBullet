-- TruthBullet In-Game Esc Menu Module (Native VGUI for 32-bit & 64-bit Garry's Mod)
-- Fixed DScrollPanel layout (scroll:Add), ConVar caching, and zero-lag host_writeconfig flushing.

if not MENU_DLL then return end

local ACCENT = Color({{ACCENT_R}}, {{ACCENT_G}}, {{ACCENT_B}}, 255)
local ACCENT_SOFT = Color({{ACCENT_R}}, {{ACCENT_G}}, {{ACCENT_B}}, 48)
local BG_OVERLAY = Color(10, 8, 9, 232)
local BG_ROW_HOVER = Color(255, 255, 255, 20)
local BORDER_SUBTLE = Color(255, 255, 255, 36)
local DASH_OFF = Color(255, 255, 255, 56)
local TEXT_MAIN = Color(245, 241, 241, 255)
local TEXT_SEC = Color(188, 178, 180, 255)
local TEXT_MUTED = Color(132, 122, 124, 255)

surface.CreateFont("TB_Title", { font = "Tahoma", size = 26, weight = 700, extended = true, antialias = true })
surface.CreateFont("TB_Header", { font = "Tahoma", size = 18, weight = 700, extended = true, antialias = true })
surface.CreateFont("TB_Section", { font = "Tahoma", size = 16, weight = 600, extended = true, antialias = true })
surface.CreateFont("TB_Row", { font = "Tahoma", size = 15, weight = 500, extended = true, antialias = true })
surface.CreateFont("TB_Value", { font = "Tahoma", size = 14, weight = 600, extended = true, antialias = true })
surface.CreateFont("TB_Desc", { font = "Tahoma", size = 14, weight = 400, extended = true, antialias = true })
surface.CreateFont("TB_Hint", { font = "Tahoma", size = 12, weight = 500, extended = true, antialias = true })
surface.CreateFont("TB_PauseBtn", { font = "Tahoma", size = 20, weight = 600, extended = true, antialias = true })
surface.CreateFont("TB_Mono", { font = "Consolas", size = 12, weight = 600, extended = true, antialias = true })

local cvarCache = {}
local configDirty = false
local lastSliderPush = 0

local function ExecEngine(cmd)
    RunGameUICommand("engine " .. cmd)
    configDirty = true
end

local function FlushEngineConfig()
    if configDirty then
        configDirty = false
        RunGameUICommand("engine host_writeconfig")
    end
end

local function CachedConVar(name)
    local cv = cvarCache[name]
    if cv == false then return nil end
    if not cv then
        cv = GetConVar(name)
        cvarCache[name] = cv or false
    end
    return cv or nil
end

local function SafeGetFloat(name, fallback)
    local cv = CachedConVar(name)
    if cv then return cv:GetFloat() end
    return fallback
end

local function SafeGetInt(name, fallback)
    local cv = CachedConVar(name)
    if cv then return cv:GetInt() end
    return fallback
end

local function SafeGetBool(name, fallback)
    local cv = CachedConVar(name)
    if cv then return cv:GetBool() end
    return fallback
end

local function FormatBind(command)
    if input and input.LookupBinding then
        local b = input.LookupBinding(command, true)
        if b and b ~= "" then
            return string.upper(b)
        end
    end
    return "НЕ НАЗНАЧЕНО"
end

local function KeyCodeToBindName(code)
    if not input or not input.GetKeyName then return nil end
    local name = input.GetKeyName(code)
    if not name or name == "" then return nil end
    return string.lower(name)
end

local tbOverlay = nil
local tbMode = "pause" -- "pause" or "settings"
local tbTab = 1        -- 1=Controls, 2=Audio, 3=Graphics
local bypassForThisPause = false
local openSettingsOnNextPause = false
local wasF9Down = false
local wasGameUIVisible = false
local activeDescTitle = "Настройки"
local activeDescBody = "Наведите курсор на любой параметр слева, чтобы увидеть подробное описание."
local capturingBind = nil

local SECTIONS = {
    { id = 1, name = "УПРАВЛЕНИЕ" },
    { id = 2, name = "ЗВУК" },
    { id = 3, name = "ГРАФИКА" }
}

local function BuildSettingsData()
    return {
        [1] = {
            { header = "Мышь" },
            {
                type = "slider",
                label = "Чувствительность мыши",
                desc = "Скорость поворота камеры (sensitivity).",
                min = 0.2, max = 10.0, decimals = 2,
                get = function() return SafeGetFloat("sensitivity", 2.0) end,
                set = function(v) ExecEngine(string.format("sensitivity %.2f", v)) end
            },
            {
                type = "stepper",
                label = "Инверсия мыши",
                desc = "Меняет направление вертикального обзора (m_pitch).",
                options = { { label = "Выкл.", val = 0.022 }, { label = "Вкл.", val = -0.022 } },
                getIdx = function() return SafeGetFloat("m_pitch", 0.022) < 0 and 2 or 1 end,
                set = function(opt) ExecEngine("m_pitch " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Фильтр мыши",
                desc = "Сглаживание движений мыши (m_filter).",
                options = { { label = "Выкл.", val = 0 }, { label = "Вкл.", val = 1 } },
                getIdx = function() return SafeGetBool("m_filter", false) and 2 or 1 end,
                set = function(opt) ExecEngine("m_filter " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Прямое управление",
                desc = "Читает мышь напрямую в обход Windows (m_rawinput).",
                options = { { label = "Выкл.", val = 0 }, { label = "Вкл.", val = 1 } },
                getIdx = function() return SafeGetBool("m_rawinput", true) and 2 or 1 end,
                set = function(opt) ExecEngine("m_rawinput " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Ускорение мыши",
                desc = "Увеличивает поворот при резком движении мыши (m_customaccel).",
                options = { { label = "Выкл.", val = 0 }, { label = "Вкл.", val = 3 } },
                getIdx = function() return SafeGetInt("m_customaccel", 0) > 0 and 2 or 1 end,
                set = function(opt) ExecEngine("m_customaccel " .. tostring(opt.val)) end
            },
            { header = "Клавиатура · Передвижение" },
            { type = "bind", label = "Вперёд", command = "+forward", desc = "Движение вперёд. Кликните и нажмите клавишу (Esc — отмена, R — снять)." },
            { type = "bind", label = "Назад", command = "+back", desc = "Движение назад. Кликните и нажмите клавишу (Esc — отмена, R — снять)." },
            { type = "bind", label = "Влево", command = "+moveleft", desc = "Шаг влево. Кликните и нажмите клавишу (Esc — отмена, R — снять)." },
            { type = "bind", label = "Вправо", command = "+moveright", desc = "Шаг вправо. Кликните и нажмите клавишу (Esc — отмена, R — снять)." },
            { type = "bind", label = "Прыжок", command = "+jump", desc = "Прыжок. Кликните и нажмите клавишу (Esc — отмена, R — снять)." },
            { type = "bind", label = "Присесть", command = "+duck", desc = "Приседание. Кликните и нажмите клавишу (Esc — отмена, R — снять)." },
            { type = "bind", label = "Использовать", command = "+use", desc = "Взаимодействие с объектами, дверями и персонажами." },
            { type = "bind", label = "Голосовой чат", command = "+voicerecord", desc = "Удерживайте для разговора в микрофон." }
        },
        [2] = {
            { header = "Громкость и связь" },
            {
                type = "slider",
                label = "Общая громкость",
                desc = "Основной уровень громкости всех звуков игры (volume).",
                min = 0.0, max = 1.0, decimals = 2,
                get = function() return SafeGetFloat("volume", 1.0) end,
                set = function(v) ExecEngine(string.format("volume %.2f", v)) end
            },
            {
                type = "slider",
                label = "Громкость музыки",
                desc = "Уровень фоновой музыки движка (snd_musicvolume).",
                min = 0.0, max = 1.0, decimals = 2,
                get = function() return SafeGetFloat("snd_musicvolume", 0.5) end,
                set = function(v) ExecEngine(string.format("snd_musicvolume %.2f", v)) end
            },
            {
                type = "stepper",
                label = "Голосовой чат",
                desc = "Полностью включает или выключает голосовой чат (voice_enable).",
                options = { { label = "Выкл.", val = 0 }, { label = "Вкл.", val = 1 } },
                getIdx = function() return SafeGetBool("voice_enable", true) and 2 or 1 end,
                set = function(opt) ExecEngine("voice_enable " .. tostring(opt.val)) end
            },
            {
                type = "slider",
                label = "Громкость игроков",
                desc = "Громкость голосов других игроков (voice_scale).",
                min = 0.0, max = 1.0, decimals = 2,
                get = function() return SafeGetFloat("voice_scale", 1.0) end,
                set = function(v) ExecEngine(string.format("voice_scale %.2f", v)) end
            }
        },
        [3] = {
            { header = "Оптимизация и экран" },
            {
                type = "stepper",
                label = "Вертикальная синхронизация (VSync)",
                desc = "Синхронизирует кадры с частотой монитора (mat_vsync) и убирает разрывы при движении камеры.",
                options = { { label = "Выкл.", val = 0 }, { label = "Вкл.", val = 1 } },
                getIdx = function() return SafeGetBool("mat_vsync", false) and 2 or 1 end,
                set = function(opt) ExecEngine("mat_vsync " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Оптимизация FPS (Многопоточность)",
                desc = "Включает gmod_mcore_test и многопоточный рендер костей и частиц. Заметно повышает FPS в лобби.",
                options = { { label = "Выкл.", val = 0 }, { label = "Вкл.", val = 1 } },
                getIdx = function() return SafeGetInt("gmod_mcore_test", 0) > 0 and 2 or 1 end,
                set = function(opt)
                    if opt.val == 1 then
                        ExecEngine("gmod_mcore_test 1")
                        ExecEngine("mat_queue_mode -1")
                        ExecEngine("cl_threaded_bone_setup 1")
                        ExecEngine("r_queued_ropes 1")
                        ExecEngine("studio_queue_mode 1")
                        ExecEngine("r_threaded_particles 1")
                        ExecEngine("r_threaded_renderables 1")
                        ExecEngine("r_threaded_client_shadow_manager 1")
                    else
                        ExecEngine("gmod_mcore_test 0")
                    end
                end
            },
            {
                type = "stepper",
                label = "Частота кадров",
                desc = "Ограничение максимального FPS (fps_max). 0 — без лимита.",
                options = {
                    { label = "Без лимита", val = 0 },
                    { label = "60 FPS", val = 60 },
                    { label = "120 FPS", val = 120 },
                    { label = "144 FPS", val = 144 },
                    { label = "240 FPS", val = 240 }
                },
                getIdx = function()
                    local v = SafeGetInt("fps_max", 0)
                    if v == 60 then return 2 end
                    if v == 120 then return 3 end
                    if v == 144 then return 4 end
                    if v == 240 then return 5 end
                    return 1
                end,
                set = function(opt) ExecEngine("fps_max " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Размытие движения",
                desc = "Управляет mat_motion_blur_enabled.",
                options = { { label = "Выкл.", val = 0 }, { label = "Вкл.", val = 1 } },
                getIdx = function() return SafeGetBool("mat_motion_blur_enabled", false) and 2 or 1 end,
                set = function(opt) ExecEngine("mat_motion_blur_enabled " .. tostring(opt.val)) end
            },
            { header = "Изображение · Расширенные" },
            {
                type = "stepper",
                label = "Качество текстур",
                desc = "Детализация поверхностей (mat_picmip).",
                options = {
                    { label = "Низкое", val = 2 },
                    { label = "Среднее", val = 1 },
                    { label = "Высокое", val = 0 },
                    { label = "Очень высокое", val = -1 }
                },
                getIdx = function()
                    local v = SafeGetInt("mat_picmip", 0)
                    if v >= 2 then return 1 end
                    if v == 1 then return 2 end
                    if v == 0 then return 3 end
                    return 4
                end,
                set = function(opt) ExecEngine("mat_picmip " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Фильтрация текстур",
                desc = "Чёткость текстур под углом (mat_forceaniso).",
                options = {
                    { label = "Билинейная", val = 0 },
                    { label = "Трилинейная", val = 1 },
                    { label = "Анизотропная 2×", val = 2 },
                    { label = "Анизотропная 4×", val = 4 },
                    { label = "Анизотропная 8×", val = 8 },
                    { label = "Анизотропная 16×", val = 16 }
                },
                getIdx = function()
                    local v = SafeGetInt("mat_forceaniso", 2)
                    if v <= 0 then return 1 end
                    if v == 1 then return 2 end
                    if v == 2 then return 3 end
                    if v <= 4 then return 4 end
                    if v <= 8 then return 5 end
                    return 6
                end,
                set = function(opt) ExecEngine("mat_forceaniso " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Сглаживание",
                desc = "Убирает «лесенки» по краям (mat_antialias). Для высокого FPS лучше выключить.",
                options = {
                    { label = "Выключено", val = 0 },
                    { label = "2× MSAA", val = 2 },
                    { label = "4× MSAA", val = 4 },
                    { label = "8× MSAA", val = 8 }
                },
                getIdx = function()
                    local v = SafeGetInt("mat_antialias", 0)
                    if v <= 0 then return 1 end
                    if v <= 2 then return 2 end
                    if v <= 4 then return 3 end
                    return 4
                end,
                set = function(opt) ExecEngine("mat_antialias " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Качество моделей",
                desc = "Детализация 3D-моделей персонажей и окружения (r_rootlod).",
                options = {
                    { label = "Низкое", val = 2 },
                    { label = "Среднее", val = 1 },
                    { label = "Высокое", val = 0 }
                },
                getIdx = function()
                    local v = SafeGetInt("r_rootlod", 0)
                    if v >= 2 then return 1 end
                    if v == 1 then return 2 end
                    return 3
                end,
                set = function(opt) ExecEngine("r_rootlod " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Качество теней",
                desc = "Детализированные тени (r_shadowrendertotexture).",
                options = { { label = "Низкое", val = 0 }, { label = "Высокое", val = 1 } },
                getIdx = function() return SafeGetBool("r_shadowrendertotexture", true) and 2 or 1 end,
                set = function(opt) ExecEngine("r_shadowrendertotexture " .. tostring(opt.val)) end
            },
            {
                type = "stepper",
                label = "Шейдеры",
                desc = "Отражения и рельеф (mat_specular и mat_bumpmap).",
                options = { { label = "Низкое", val = 0 }, { label = "Среднее", val = 1 }, { label = "Высокое", val = 2 } },
                getIdx = function()
                    if SafeGetBool("mat_bumpmap", true) and SafeGetBool("mat_specular", true) then return 3 end
                    if SafeGetBool("mat_specular", true) then return 2 end
                    return 1
                end,
                set = function(opt)
                    ExecEngine("mat_specular " .. (opt.val >= 1 and "1" or "0"))
                    ExecEngine("mat_bumpmap " .. (opt.val >= 2 and "1" or "0"))
                end
            },
            {
                type = "stepper",
                label = "Отражения в воде",
                desc = "Режим отражений (r_waterforceexpensive). Простые повышают FPS.",
                options = { { label = "Простые", val = 0 }, { label = "Полные", val = 1 } },
                getIdx = function() return SafeGetBool("r_waterforceexpensive", false) and 2 or 1 end,
                set = function(opt) ExecEngine("r_waterforceexpensive " .. tostring(opt.val)) end
            }
        }
    }
end

local function RebuildOverlayContent()
    if not IsValid(tbOverlay) then return end
    tbOverlay:Clear()
    capturingBind = nil

    local w, h = ScrW(), ScrH()
    tbOverlay:SetSize(w, h)
    tbOverlay:SetPos(0, 0)

    if tbMode == "pause" then
        local brand = vgui.Create("DLabel", tbOverlay)
        brand:SetFont("TB_Title")
        brand:SetTextColor(TEXT_MAIN)
        brand:SetText("TRUTH BULLET")
        brand:SizeToContents()
        brand:SetPos(72, 64)

        local sub = vgui.Create("DLabel", tbOverlay)
        sub:SetFont("TB_Mono")
        sub:SetTextColor(ACCENT)
        sub:SetText("SHINRI TRIAL · ПАУЗА")
        sub:SizeToContents()
        sub:SetPos(74, 96)

        local actions = {
            { label = "Продолжить", accent = true, fn = function() FlushEngineConfig(); RunGameUICommand("ResumeGame") end },
            { label = "Настройки", fn = function() tbMode = "settings"; RebuildOverlayContent() end },
            { label = "Стандартное меню GMod", fn = function() FlushEngineConfig(); bypassForThisPause = true; tbOverlay:SetVisible(false) end },
            { label = "Отключиться", fn = function() FlushEngineConfig(); RunGameUICommand("Disconnect") end },
            { label = "Выйти из игры", fn = function() FlushEngineConfig(); RunGameUICommand("QuitNoConfirm") end }
        }

        local startY = math.floor(h * 0.34)
        for i, act in ipairs(actions) do
            local btn = vgui.Create("DButton", tbOverlay)
            btn:SetText("")
            btn:SetPos(72, startY + (i - 1) * 58)
            btn:SetSize(330, 48)
            btn.Paint = function(self, bw, bh)
                local hovered = self:IsHovered()
                if act.accent then
                    local col = hovered and Color(math.min(255, ACCENT.r + 22), math.min(255, ACCENT.g + 22), math.min(255, ACCENT.b + 22), 255) or ACCENT
                    draw.RoundedBox(6, 0, 0, bw, bh, col)
                    draw.SimpleText(act.label, "TB_PauseBtn", 22, bh / 2, Color(250, 246, 246), TEXT_ALIGN_LEFT, TEXT_ALIGN_CENTER)
                else
                    if hovered then
                        draw.RoundedBox(4, 0, 0, bw, bh, BG_ROW_HOVER)
                        surface.SetDrawColor(ACCENT)
                        surface.DrawRect(0, 8, 3, bh - 16)
                    end
                    draw.SimpleText(act.label, "TB_PauseBtn", 22, bh / 2, hovered and TEXT_MAIN or TEXT_SEC, TEXT_ALIGN_LEFT, TEXT_ALIGN_CENTER)
                end
            end
            btn.DoClick = act.fn
        end
        return
    end

    -- AAA Split-Screen Settings
    local padX = math.max(36, math.floor(w * 0.045))
    local topH = 88
    local botH = 50
    local bodyY = topH + 8
    local bodyH = math.max(240, h - topH - botH - 16)
    local leftW = math.floor((w - padX * 2) * 0.58)
    local divX = padX + leftW + 22
    local rightX = divX + 26
    local rightW = math.max(220, w - padX - rightX)

    local backBtn = vgui.Create("DButton", tbOverlay)
    backBtn:SetText("")
    backBtn:SetPos(padX, 26)
    backBtn:SetSize(220, 40)
    backBtn.Paint = function(self, bw, bh)
        draw.SimpleText("<  НАСТРОЙКИ", "TB_Header", 0, bh / 2, self:IsHovered() and ACCENT or TEXT_MAIN, TEXT_ALIGN_LEFT, TEXT_ALIGN_CENTER)
    end
    backBtn.DoClick = function()
        FlushEngineConfig()
        tbMode = "pause"
        RebuildOverlayContent()
    end

    local tabBarW = 480
    local tabBarX = math.floor((w - tabBarW) / 2)
    for i, sec in ipairs(SECTIONS) do
        local btn = vgui.Create("DButton", tbOverlay)
        btn:SetText("")
        btn:SetSize(152, 38)
        btn:SetPos(tabBarX + (i - 1) * 164, 27)
        local secId = sec.id
        btn.Paint = function(self, bw, bh)
            local active = (tbTab == secId)
            if active then
                draw.RoundedBox(4, 0, 0, bw, bh, ACCENT_SOFT)
                surface.SetDrawColor(ACCENT)
                surface.DrawRect(12, bh - 2, bw - 24, 2)
            elseif self:IsHovered() then
                draw.RoundedBox(4, 0, 0, bw, bh, BG_ROW_HOVER)
            end
            draw.SimpleText(sec.name, "TB_Mono", bw / 2, bh / 2, active and TEXT_MAIN or TEXT_MUTED, TEXT_ALIGN_CENTER, TEXT_ALIGN_CENTER)
        end
        btn.DoClick = function()
            FlushEngineConfig()
            tbTab = secId
            RebuildOverlayContent()
        end
    end

    local descTitleLbl = vgui.Create("DLabel", tbOverlay)
    descTitleLbl:SetFont("TB_Title")
    descTitleLbl:SetTextColor(TEXT_MAIN)
    descTitleLbl:SetPos(rightX, bodyY + 6)
    descTitleLbl:SetSize(rightW, 38)
    descTitleLbl:SetText(activeDescTitle)

    local descLine = vgui.Create("DPanel", tbOverlay)
    descLine:SetPos(rightX, bodyY + 48)
    descLine:SetSize(rightW, 1)
    descLine.Paint = function(_, lw, lh)
        surface.SetDrawColor(BORDER_SUBTLE)
        surface.DrawRect(0, 0, lw, lh)
    end

    local descBodyLbl = vgui.Create("DLabel", tbOverlay)
    descBodyLbl:SetFont("TB_Desc")
    descBodyLbl:SetTextColor(TEXT_SEC)
    descBodyLbl:SetWrap(true)
    descBodyLbl:SetAutoStretchVertical(true)
    descBodyLbl:SetPos(rightX, bodyY + 64)
    descBodyLbl:SetSize(rightW, 200)
    descBodyLbl:SetText(activeDescBody)

    local function SetDesc(title, body)
        activeDescTitle = title or ""
        activeDescBody = body or ""
        if IsValid(descTitleLbl) then descTitleLbl:SetText(activeDescTitle) end
        if IsValid(descBodyLbl) then descBodyLbl:SetText(activeDescBody) end
    end

    local vDiv = vgui.Create("DPanel", tbOverlay)
    vDiv:SetPos(divX, bodyY)
    vDiv:SetSize(1, bodyH)
    vDiv.Paint = function(_, dw, dh)
        surface.SetDrawColor(BORDER_SUBTLE)
        surface.DrawRect(0, 0, dw, dh)
    end

    -- IMPORTANT: Use scroll:Add(...) so all rows live inside the DScrollPanel canvas and scroll cleanly!
    local scroll = vgui.Create("DScrollPanel", tbOverlay)
    scroll:SetPos(padX, bodyY)
    scroll:SetSize(leftW, bodyH)

    local items = BuildSettingsData()[tbTab] or {}
    for _, item in ipairs(items) do
        if item.header then
            local hdr = scroll:Add("DPanel")
            hdr:Dock(TOP)
            hdr:SetTall(42)
            hdr:DockMargin(0, 8, 8, 4)
            hdr.Paint = function(_, hw, hh)
                draw.SimpleText(item.header, "TB_Section", 12, hh - 16, TEXT_MAIN, TEXT_ALIGN_LEFT, TEXT_ALIGN_BOTTOM)
                surface.SetDrawColor(BORDER_SUBTLE)
                surface.DrawRect(12, hh - 2, hw - 24, 1)
            end
        elseif item.type == "stepper" then
            local row = scroll:Add("DPanel")
            row:Dock(TOP)
            row:SetTall(46)
            row:DockMargin(0, 1, 8, 1)
            row.OnCursorEntered = function() SetDesc(item.label, item.desc) end
            row.Paint = function(self, rw, rh)
                if self:IsHovered() or self:IsChildHovered() then
                    draw.RoundedBox(4, 0, 0, rw, rh, BG_ROW_HOVER)
                end
                draw.SimpleText(item.label, "TB_Row", 12, rh / 2, TEXT_MAIN, TEXT_ALIGN_LEFT, TEXT_ALIGN_CENTER)

                local idx = item.getIdx()
                local opt = item.options[idx] or item.options[1]
                local centerX = rw - 118
                draw.SimpleText(opt.label, "TB_Value", centerX, rh / 2 - 5, TEXT_MAIN, TEXT_ALIGN_CENTER, TEXT_ALIGN_CENTER)

                local count = #item.options
                local dashW = math.min(20, math.floor(110 / math.max(1, count)) - 3)
                local totalW = count * dashW + (count - 1) * 4
                local startX = centerX - math.floor(totalW / 2)
                for di = 1, count do
                    surface.SetDrawColor(di == idx and ACCENT or DASH_OFF)
                    surface.DrawRect(startX + (di - 1) * (dashW + 4), rh / 2 + 9, dashW, 2)
                end
            end

            local leftBtn = vgui.Create("DButton", row)
            leftBtn:SetText("")
            leftBtn:SetSize(32, 34)
            leftBtn.Paint = function(self, bw, bh)
                draw.SimpleText("<", "TB_Value", bw / 2, bh / 2, self:IsHovered() and TEXT_MAIN or TEXT_MUTED, TEXT_ALIGN_CENTER, TEXT_ALIGN_CENTER)
            end

            local rightBtn = vgui.Create("DButton", row)
            rightBtn:SetText("")
            rightBtn:SetSize(32, 34)
            rightBtn.Paint = function(self, bw, bh)
                draw.SimpleText(">", "TB_Value", bw / 2, bh / 2, self:IsHovered() and TEXT_MAIN or TEXT_MUTED, TEXT_ALIGN_CENTER, TEXT_ALIGN_CENTER)
            end

            row.PerformLayout = function(_, rw, rh)
                leftBtn:SetPos(rw - 216, math.floor((rh - 34) / 2))
                rightBtn:SetPos(rw - 42, math.floor((rh - 34) / 2))
            end

            local function Step(delta)
                SetDesc(item.label, item.desc)
                local count = #item.options
                local cur = item.getIdx()
                local nxt = ((cur - 1 + delta) % count) + 1
                item.set(item.options[nxt])
                FlushEngineConfig()
            end

            leftBtn.DoClick = function() Step(-1) end
            rightBtn.DoClick = function() Step(1) end
        elseif item.type == "slider" then
            local row = scroll:Add("DPanel")
            row:Dock(TOP)
            row:SetTall(44)
            row:DockMargin(0, 1, 8, 1)
            row.OnCursorEntered = function() SetDesc(item.label, item.desc) end
            row.Paint = function(self, rw, rh)
                if self:IsHovered() or self:IsChildHovered() then
                    draw.RoundedBox(4, 0, 0, rw, rh, BG_ROW_HOVER)
                end
                draw.SimpleText(item.label, "TB_Row", 12, rh / 2, TEXT_MAIN, TEXT_ALIGN_LEFT, TEXT_ALIGN_CENTER)
                local fmt = "%." .. tostring(item.decimals or 2) .. "f"
                draw.SimpleText(string.format(fmt, item.get()), "TB_Mono", rw - 208, rh / 2, TEXT_SEC, TEXT_ALIGN_RIGHT, TEXT_ALIGN_CENTER)
            end

            local slider = vgui.Create("DNumSlider", row)
            slider:SetSize(184, 32)
            slider:SetMin(item.min)
            slider:SetMax(item.max)
            slider:SetDecimals(item.decimals or 2)
            slider:SetValue(item.get())
            if IsValid(slider.Label) then slider.Label:SetVisible(false) end
            if IsValid(slider.TextArea) then slider.TextArea:SetVisible(false) end
            slider.OnValueChanged = function(_, newVal)
                local now = RealTime and RealTime() or SysTime()
                if now - lastSliderPush < 0.06 then return end
                lastSliderPush = now
                SetDesc(item.label, item.desc)
                item.set(newVal)
            end

            row.PerformLayout = function(_, rw, rh)
                slider:SetPos(rw - 196, math.floor((rh - 32) / 2))
            end
        elseif item.type == "bind" then
            local row = scroll:Add("DButton")
            row:SetText("")
            row:Dock(TOP)
            row:SetTall(42)
            row:DockMargin(0, 1, 8, 1)
            row.OnCursorEntered = function() SetDesc(item.label, item.desc) end
            row.Paint = function(self, rw, rh)
                local isCap = capturingBind and capturingBind.command == item.command
                if isCap then
                    draw.RoundedBox(4, 0, 0, rw, rh, ACCENT_SOFT)
                    surface.SetDrawColor(ACCENT)
                    surface.DrawOutlinedRect(0, 0, rw, rh, 1)
                elseif self:IsHovered() then
                    draw.RoundedBox(4, 0, 0, rw, rh, BG_ROW_HOVER)
                end
                draw.SimpleText(item.label, "TB_Row", 12, rh / 2, TEXT_MAIN, TEXT_ALIGN_LEFT, TEXT_ALIGN_CENTER)
                local txt = isCap and "[ Нажмите клавишу... ]" or ('" ' .. FormatBind(item.command) .. ' "')
                draw.SimpleText(txt, "TB_Mono", rw - 24, rh / 2, isCap and ACCENT or TEXT_SEC, TEXT_ALIGN_RIGHT, TEXT_ALIGN_CENTER)
            end
            row.DoClick = function()
                SetDesc(item.label, item.desc)
                capturingBind = { command = item.command, label = item.label }
            end
        end
    end

    local hint = vgui.Create("DLabel", tbOverlay)
    hint:SetFont("TB_Hint")
    hint:SetTextColor(TEXT_MUTED)
    hint:SetText("Q / E — переключение разделов    ·    Esc — назад / сохранить    ·    R при бинде — удалить клавишу")
    hint:SizeToContents()
    hint:SetPos(padX, h - 34)
end

local function EnsureOverlay()
    if IsValid(tbOverlay) then return tbOverlay end
    if not IsValid(pnlMainMenu) then return nil end

    tbOverlay = vgui.Create("DPanel", pnlMainMenu)
    tbOverlay:SetSize(ScrW(), ScrH())
    tbOverlay:SetPos(0, 0)
    tbOverlay:SetZPos(32000)
    tbOverlay:SetVisible(false)
    tbOverlay:SetKeyboardInputEnabled(true)
    tbOverlay:SetMouseInputEnabled(true)

    tbOverlay.Paint = function(_, pw, ph)
        surface.SetDrawColor(BG_OVERLAY)
        surface.DrawRect(0, 0, pw, ph)
    end

    tbOverlay.OnKeyCodePressed = function(_, code)
        if capturingBind then
            if code == KEY_ESCAPE then
                capturingBind = nil
                return true
            elseif code == KEY_R then
                local existing = input.LookupBinding(capturingBind.command, true)
                if existing and existing ~= "" then
                    ExecEngine("unbind " .. existing)
                    FlushEngineConfig()
                end
                capturingBind = nil
                return true
            else
                local keyName = KeyCodeToBindName(code)
                if keyName then
                    ExecEngine('bind "' .. keyName .. '" "' .. capturingBind.command .. '"')
                    FlushEngineConfig()
                end
                capturingBind = nil
                return true
            end
        end

        if tbMode == "settings" then
            if code == KEY_Q then
                FlushEngineConfig()
                tbTab = ((tbTab - 2) % #SECTIONS) + 1
                RebuildOverlayContent()
                return true
            elseif code == KEY_E then
                FlushEngineConfig()
                tbTab = (tbTab % #SECTIONS) + 1
                RebuildOverlayContent()
                return true
            elseif code == KEY_ESCAPE then
                FlushEngineConfig()
                tbMode = "pause"
                RebuildOverlayContent()
                return true
            end
        end
    end

    return tbOverlay
end

hook.Add("Think", "TruthBullet_EscMenuThink", function()
    local uiVisible = gui.IsGameUIVisible()

    if input and input.IsKeyDown and KEY_F9 then
        local isF9Down = input.IsKeyDown(KEY_F9)
        if isF9Down and not wasF9Down and IsInGame() and not uiVisible then
            openSettingsOnNextPause = true
            bypassForThisPause = false
            tbMode = "settings"
            tbTab = 3
            RunGameUICommand("engine gameui_activate")
        end
        wasF9Down = isF9Down
    end

    if not uiVisible then
        if wasGameUIVisible then
            FlushEngineConfig()
            bypassForThisPause = false
            openSettingsOnNextPause = false
            capturingBind = nil
            if IsValid(tbOverlay) and tbOverlay:IsVisible() then
                tbOverlay:SetVisible(false)
            end
            wasGameUIVisible = false
        end
        return
    end

    if IsInGame() and not bypassForThisPause then
        local ov = EnsureOverlay()
        if IsValid(ov) then
            if not wasGameUIVisible then
                if openSettingsOnNextPause then
                    openSettingsOnNextPause = false
                    tbMode = "settings"
                else
                    tbMode = "pause"
                end
                RebuildOverlayContent()
                ov:MakePopup()
            elseif not ov:IsVisible() then
                ov:SetVisible(true)
                ov:MoveToFront()
            elseif ov:GetWide() ~= ScrW() or ov:GetTall() ~= ScrH() then
                RebuildOverlayContent()
            end
        end
    elseif IsValid(tbOverlay) and tbOverlay:IsVisible() then
        tbOverlay:SetVisible(false)
    end

    wasGameUIVisible = true
end)
