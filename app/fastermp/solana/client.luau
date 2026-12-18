-- Solana Cheat, in each player's game: F7, /solana, or F3 then Solana Cheat. The server says whether this player may use
-- it (its admins: the host); what concerns this player alone is done here, the rest is asked of the server.
local LANG = "{{LANG}}"
local KEY = "f7"
local TEXT = {
	title = { fr = "Solana Cheat (F7)", en = "Solana Cheat (F7)", es = "Solana Cheat (F7)", it = "Solana Cheat (F7)", ru = "Solana Cheat (F7)" },
	refused = { fr = "Solana Cheat : réservé à l'hôte de la partie.", en = "Solana Cheat: for the game's host only.",
		es = "Solana Cheat: solo para el anfitrión de la partida.", it = "Solana Cheat: solo per l'host della partita.",
		ru = "Solana Cheat: только для хоста игры." },
}
local function text(k) return TEXT[k][LANG] or TEXT[k].en end

local open = false
local flags = { god = false, never = false, noclip = false }

local function hide()
	open = false
	SendNUIMessage({ action = "solana:hide" })
	SetNuiFocus(false, false)
end

local function ask() net.emit("solana:open") end

net.on("solana:state", function(s)
	if type(s) ~= "table" then return end
	if not s.admin then return ui.notify(text("refused"), 4000) end
	s.flags = flags
	if open then return SendNUIMessage({ action = "solana:state", state = s }) end
	if type(IsNuiReady) == "function" and not IsNuiReady() then return end
	SetNuiFocusKeepInput(false)
	if not SetNuiFocus(true, true) then return end
	open = true
	SendNUIMessage({ action = "solana:show", state = s })
end)

net.on("solana:said", function(code, extra)
	SendNUIMessage({ action = "solana:said", code = code, extra = extra })
end)

RegisterNUICallback("close", function(_, reply) reply({ ok = true }); hide() end)
RegisterNUICallback("refresh", function(_, reply) reply({ ok = true }); ask() end)
RegisterNUICallback("act", function(d, reply)
	if type(d) ~= "table" or type(d.id) ~= "string" then return reply({ ok = false }) end
	local id, on = d.id, d.on == true
	local ok, why = true, nil
	if id == "heal" then
		ok = health.set(100000)
	elseif id == "revive" then
		health.revive()
	elseif id == "god" then
		flags.god = on
		ped.set({ invincible = on })
	elseif id == "clearwanted" then
		ok = wanted.clear()
	elseif id == "never" then
		flags.never = on
		wanted.set_max(if on then 0 else nil)
		if on then wanted.clear() end
	elseif id == "noclip" then
		flags.noclip = on
		noclip.set(on)
	elseif id == "waypoint" then
		local x, y, z = waypoint()
		if x then teleport.to(x, y, z, true) else ok, why = false, "no_waypoint" end
	elseif id == "repair" then
		ok, why = car.repair()
	elseif id == "flip" then
		ok, why = car.flip()
	elseif id == "ammo" then
		local _, most = ammo.count()
		ok = ammo.fill(most or 9999)
	elseif id == "goto" then
		if type(d.target) == "number" then teleport.player("#" .. d.target) end
	else
		-- The shared world: the server does it, and answers with solana:said.
		net.emit("solana:do", id, d.a, d.b)
		return reply({ ok = true, sent = true })
	end
	reply({ ok = ok ~= false, why = if type(why) == "string" then why else nil })
end)

local function publish()
	if type(ui.page) ~= "function" then return end
	ui.page({ title = "Solana Cheat", rows = { { id = "open", label = text("title"), admin = true } } })
end
on("resource_started", publish)
on("menu_select", function(id) if id == "open" then ask() end end)
register_command("solana", function() ask() end, { help = "Solana Cheat (F7)" })

local hasKey = type(input.has_key) == "function" and input.has_key(KEY)
on("tick", function()
	if open then
		if type(IsNuiFocused) == "function" and not IsNuiFocused() then hide() end
		return
	end
	if hasKey and (type(input.overlay_busy) ~= "function" or not input.overlay_busy()) and input.pressed(KEY) then ask() end
end)
