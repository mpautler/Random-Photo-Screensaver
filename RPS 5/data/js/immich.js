/**
 * Photos tab when the photos come from Immich: the connection and the filters.
 *
 * The controls here have no id and the class noSetting: they are not settings of their own (the page saves every
 * input with an id). The filter is saved as one JSON setting, immichFilter; its fields are those of ImmichFilter.cs.
 * The API key only goes to the program (jsImmichConnect), which stores it encrypted and never gives it back.
 **/
var immich = (function() {
	var connected = false, optionsLoaded = false, countId = 0, countTimer = null;
	var filter = null;
	var names = {}; // names of the chosen people, albums and tags, so they can be shown while the server is off

	// The pickers: which filter fields they fill. A picker with several groups shows a heading for each.
	var pickers = {
		people: { empty: "Anyone", groups: [{ field: "people", options: "people" }] },
		albums: { empty: "Any album", groups: [{ field: "albums", options: "albums" }] },
		tags: { empty: "Any tag", groups: [{ field: "tags", options: "tags" }] },
		places: { empty: "Anywhere", groups: [{ field: "countries", options: "countries", label: "Countries" }, { field: "states", options: "states", label: "States and regions" }, { field: "cities", options: "cities", label: "Cities" }] },
		cameras: { empty: "Any camera", groups: [{ field: "cameras", options: "cameras" }] },
		years: { empty: "All years", groups: [{ field: "years", options: "years", number: true }] },
		folders: { button: "Browse\u2026", none: "The list of folders is there once the screensaver has read the photos from Immich", groups: [{ field: "folders", options: "folders" }] },
		notFolders: { button: "Browse\u2026", none: "The list of folders is there once the screensaver has read the photos from Immich", groups: [{ field: "notFolders", options: "folders" }] },
		without: { empty: "Nothing", groups: [{ field: "notPeople", options: "people", label: "People" }, { field: "notAlbums", options: "albums", label: "Albums" }, { field: "notTags", options: "tags", label: "Tags" }] }
	};
	var options = {};

	function host(name) { return typeof(window.external[name]) !== "undefined"; }
	function isImmich() { return $("#photoSourceImmich").prop("checked"); }
	function list(field) { return Array.isArray(filter[field]) ? filter[field] : []; }

	function defaults() {
		return { type: "", favorite: false, rating: 0, people: [], peopleAll: false, albums: [], tags: [], notPeople: [], notAlbums: [], notTags: [],
			countries: [], states: [], cities: [], cameras: [], dateMode: "", years: [], months: [], from: "", to: "", recentDays: 365, dayWindow: 2,
			folders: [], notFolders: [], search: "", searchLimit: 500 };
	}

	function read() {
		var saved = {};
		try { saved = JSON.parse($("#immichFilter").val() || "{}") || {}; } catch (e) { }
		names = saved.names || {};
		filter = $.extend(defaults(), saved);
		delete filter.names;
		if (filter.dateMode != "day") filter.dayWindow = defaults().dayWindow; // never used, so not a choice (it used to be 3)
		if ($.trim(filter.folder)) filter.folders = list("folders").concat($.trim(filter.folder)); // "Path contains", from before there could be several
		delete filter.folder;
	}

	// Whether anything is chosen (what a mode's own fields hold doesn't matter while another mode is on)
	function anyFilter() {
		var f = filter;
		if (f.type || f.favorite || f.rating > 0 || $.trim(f.search)) return true;
		for (var p in pickers) {
			if (p == "years") continue;
			for (var g = 0; g < pickers[p].groups.length; g++) if (list(pickers[p].groups[g].field).length > 0) return true;
		}
		if (f.dateMode == "years") return list("years").length + list("months").length > 0;
		if (f.dateMode == "range") return !!(f.from || f.to);
		return f.dateMode == "recent" || f.dateMode == "day";
	}

	function changed() {
		var saved = $.extend({}, filter), used = {};
		["people", "albums", "tags", "notPeople", "notAlbums", "notTags"].forEach(function(field) {
			list(field).forEach(function(id) { if (names[id]) used[id] = names[id]; });
		});
		saved.names = names = used;
		$("#immichFilter").val(JSON.stringify(saved));
		settingChanged($("#immichFilter")[0]);
		if (anyFilter() && !$("#immichUseFilter").prop("checked")) {
			$("#immichUseFilter").prop("checked", true);
			settingChanged($("#immichUseFilter")[0]);
		}
		show();
		count();
	}

	// ---- showing the filter ----

	function nameOf(group, value) {
		if (names[value]) return names[value];
		var found = (options[group.options] || []).filter(function(o) { return String(o.id) == String(value); })[0];
		return found ? found.name : group.options == "people" || group.options == "albums" || group.options == "tags" ? "(removed in Immich)" : String(value);
	}

	function show() {
		$("#immichFilters [data-field]").each(function() {
			var value = filter[$(this).data("field")];
			if (this.type == "checkbox") $(this).prop("checked", !!value);
			else if (document.activeElement !== this) $(this).val(String(value));
		});
		$("#immichFilters [data-lines]").each(function() { if (document.activeElement !== this) $(this).val(list($(this).data("lines")).join("\n")); });
		$("#immichFilters .immichMonth").each(function() { $(this).prop("checked", list("months").indexOf(Number(this.value)) >= 0); });
		$("#immichFilters [data-mode]").each(function() { $(this).toggle($(this).data("mode") == filter.dateMode); });
		$("#immichFilters .immichPeopleAll").toggle(list("people").length > 1);
		$("#immichFilters .immichSearchLimit").toggle($.trim(filter.search) != "");
		$("#immichFilters .immichPicker").each(function() {
			var picker = pickers[$(this).data("picker")], chosen = [];
			picker.groups.forEach(function(g) { list(g.field).forEach(function(v) { chosen.push(nameOf(g, v)); }); });
			$(".multiSelectButton .text", this).text(picker.button ? picker.button : chosen.length ? chosen.join(", ") : picker.empty);
			$(".multiSelectButton", this).attr("title", chosen.join(", "));
		});
	}

	// Long lists (thousands of cities) are cut off; the search box finds the rest
	var maxShown = 300;

	function fillPicker($picker) {
		var picker = pickers[$picker.data("picker")];
		var search = ($(".immichPickerSearch", $picker).val() || "").toLowerCase();
		var $list = $(".multiSelectList", $picker).empty(), shown = 0, more = 0, total = 0;
		picker.groups.forEach(function(group) {
			var all = (options[group.options] || []).slice();
			// Chosen earlier and no longer offered: still there to be unticked
			list(group.field).forEach(function(v) {
				if (!all.some(function(o) { return String(o.id) == String(v); })) all.push({ id: v, name: nameOf(group, v) });
			});
			total += all.length;
			var chosen = function(o) { return list(group.field).map(String).indexOf(String(o.id)) >= 0; };
			all = all.filter(function(o) { return search == "" || String(o.name).toLowerCase().indexOf(search) >= 0; });
			// Ticked ones first
			all = all.filter(chosen).concat(all.filter(function(o) { return !chosen(o); }));
			if (all.length > 0 && group.label) $list.append($("<div class='immichPickerGroup'/>").text(group.label));
			all.forEach(function(o) {
				if (shown >= maxShown) { more++; return; }
				shown++;
				var $label = $("<label/>").append($("<input type='checkbox' class='noSetting immichOption'/>").prop("checked", chosen(o)).data({ value: o.id, group: group, name: o.name })).append(document.createTextNode(" " + o.name + " "));
				if (o.count != null) $label.append($("<span class='count'/>").text("(" + Number(o.count).toLocaleString() + ")"));
				$list.append($label);
			});
		});
		if (more > 0) $list.append($("<div class='empty'/>").text(more.toLocaleString() + " more: type to search"));
		if (shown == 0) $list.append($("<div class='empty'/>").text(total > 0 ? "Nothing found" : !connected ? "Connect to Immich first" : optionsLoaded ? picker.none || "None in Immich" : "Loading\u2026"));
	}

	// ---- the number of photos ----

	function count() {
		clearTimeout(countTimer);
		if (!connected || !isImmich()) return $("#immichCount").text("");
		$("#immichCount").removeClass("important").text("Counting\u2026");
		var id = ++countId;
		countTimer = setTimeout(function() {
			if (host("jsImmichCount")) window.external.jsImmichCount(id, $("#immichUseFilter").prop("checked") ? $("#immichFilter").val() || "" : "");
		}, 400);
	}

	// Called from the program
	function countDone(json) {
		var r = JSON.parse(json);
		if (r.id != countId) return; // the filter was changed since
		if (r.error) return $("#immichCount").addClass("important").text(r.error);
		var n = Number(r.count).toLocaleString(), text;
		if (!$("#immichUseFilter").prop("checked")) text = "Filters are off: all " + n + " photos and videos are shown.";
		else if (r.count == 0 && filter.dateMode == "day") text = "No photos around today's date in earlier years: until there are, the other choices apply to photos of any date.";
		else if (r.count == 0) text = "No photos match. Leave out one of the choices.";
		else if (r.best) text = "Shows the " + n + " best matches.";
		else text = "Shows " + n + " of " + Number(r.total).toLocaleString() + " photos and videos.";
		$("#immichCount").toggleClass("important", r.count == 0).text(text);
	}

	// ---- the connection ----

	function message(text, kind) {
		$("#immichResult").removeClass("ok warning checking").addClass(kind || "").text(text).toggle(!!text);
	}

	// Marks what the key has and lacks in the list of permissions; nothing is marked while that isn't known
	function showPermissions(granted) {
		var known = !!granted && granted.length > 0;
		$("#immichPermissions [data-permission]").each(function() {
			var has = known && (granted.indexOf("all") >= 0 || granted.indexOf($(this).data("permission")) >= 0);
			$(this).toggleClass("granted", has).toggleClass("missing", known && !has);
			$(".immichPermissionState", this).text(!known ? "" : has ? "OK" : "Missing");
		});
		// Nothing left to do there: folded away
		var complete = known && $("#immichPermissions .missing").length == 0;
		$("#immichPermissions").prop("open", !complete);
		$("#immichPermissions summary").text("Permissions of the API key" + (complete ? ": all OK" : ""));
	}

	function showConnection(status) {
		connected = !!status.connected;
		if (status.server) $("#immichServer").val(status.server);
		$("#immichKey").val("").attr("placeholder", connected ? "Saved. Paste a new key to replace it" : "Paste the API key");
		$("#immichDisconnect").toggle(connected);
		$("#immichRunning").toggle(!!status.running && (status.running == "immich") != isImmich());
	}

	function connect(event) {
		if (event) event.preventDefault();
		if ($("#immichConnect").hasClass("disabled")) return;
		if (!host("jsImmichConnect")) return alert("Can't connect in preview browser mode");
		$("#immichConnect").addClass("disabled");
		message("Connecting\u2026", "checking");
		window.external.jsImmichConnect($("#immichServer").val(), $("#immichKey").val());
	}

	// Called from the program
	function connectDone(json) {
		var r = JSON.parse(json);
		$("#immichConnect").removeClass("disabled");
		showPermissions(r.granted);
		if (!r.ok) return message(r.message, "warning");
		showConnection(r);
		message(r.message, r.missing && r.missing.length ? "warning" : "ok");
		loadOptions();
		count();
	}

	function disconnect(event) {
		event.preventDefault();
		if (host("jsImmichDisconnect")) window.external.jsImmichDisconnect("dummy");
		optionsLoaded = false;
		options = {};
		showConnection({ connected: false });
		showPermissions(null);
		message("The address and key were removed from this computer.", "ok");
		count();
	}

	function loadOptions() {
		if (connected && host("jsImmichOptions")) window.external.jsImmichOptions("dummy");
	}

	// Called from the program
	function optionsDone(json) {
		var r = JSON.parse(json);
		if (r.error) return message(r.error, "warning");
		options = r;
		optionsLoaded = true;
		showPermissions(r.granted);
		["people", "albums", "tags"].forEach(function(kind) { (r[kind] || []).forEach(function(o) { names[o.id] = o.name; }); });
		show();
		$("#immichFilters .immichPicker.open").each(function() { fillPicker($(this)); });
	}

	// ---- start ----

	function updateSource() {
		$("body").toggleClass("source-immich", isImmich());
		// Immich's "created" date is the date taken, so that order is only offered if it was chosen already
		$("label[for=sortByCreation]").toggle(!isImmich() || $("#sortByCreation").prop("checked"));
		if (typeof(onScreenEditor) !== "undefined") onScreenEditor.show();
		var status = { connected: false };
		if (host("jsImmichStatus")) try { status = JSON.parse(window.external.jsImmichStatus("dummy")); } catch (e) { }
		showConnection(status);
		if (isImmich() && connected && !optionsLoaded) loadOptions();
		count();
	}

	// The settings were filled in (persistantConfigLoaded)
	function loaded() {
		read();
		show();
		updateSource();
	}

	$(function() {
		$("input[name=photoSource]").change(function() {
			setTimeout(function() { updateSource(); updatePhotosSummary(); }, 0); // after the setting was saved
		});
		$("#immichConnect").click(connect);
		$("#immichDisconnect").click(disconnect);
		$("#immichServer, #immichKey").keydown(function(event) { if (event.which === 13) connect(event); });
		$("#immichUseFilter").change(function() { count(); setTimeout(updatePhotosSummary, 0); });
		$("#immichClearFilter").click(function(event) {
			event.preventDefault();
			filter = defaults();
			changed();
			$("#immichUseFilter").prop("checked", false);
			settingChanged($("#immichUseFilter")[0]);
			count();
		});

		$("#immichFilters").on("input change", "[data-field]", function() {
			var field = $(this).data("field"), value = this.type == "checkbox" ? this.checked : this.value;
			if ($(this).data("number")) {
				value = Math.round(Number(value));
				var min = Number($(this).attr("min") || 0), max = Number($(this).attr("max") || 1000000);
				if (isNaN(value) || this.value === "") return;
				value = Math.min(max, Math.max(min, value));
			}
			if (filter[field] === value) return;
			filter[field] = value;
			changed();
		});
		$("#immichFilters").on("input change", "[data-lines]", function() {
			var field = $(this).data("lines"), lines = this.value.split("\n").map($.trim).filter(function(l, i, all) { return l != "" && all.indexOf(l) == i; });
			if (lines.join("\n") == list(field).join("\n")) return;
			filter[field] = lines;
			changed();
		});
		$("#immichFilters").on("change", ".immichMonth", function() {
			filter.months = $("#immichFilters .immichMonth:checked").map(function() { return Number(this.value); }).get();
			changed();
		});

		$("#immichFilters .immichPicker").each(function() {
			var $picker = $(this).addClass("multiSelect");
			$picker.append($("<a href='#' class='multiSelectButton'><span class='text'></span><span class='arrow'>\u25BE</span></a>"))
				.append($("<div class='multiSelectPanel'><div class='multiSelectActions'><input type='text' class='noSetting immichPickerSearch' placeholder='Search' spellcheck='false' autocomplete='off'/> <a href='#' class='immichPickerClear'>Clear</a></div><div class='multiSelectList'></div></div>"));
		});
		$("#immichFilters").on("click", ".multiSelectButton", function(event) {
			event.preventDefault();
			var $picker = $(this).closest(".immichPicker"), open = !$picker.hasClass("open");
			$("#immichFilters .immichPicker").removeClass("open");
			if (!open) return;
			$(".immichPickerSearch", $picker).val("");
			fillPicker($picker.addClass("open"));
			$(".immichPickerSearch", $picker).focus();
		});
		$("#immichFilters").on("input", ".immichPickerSearch", function() { fillPicker($(this).closest(".immichPicker")); });
		$("#immichFilters").on("click", ".immichPickerClear", function(event) {
			event.preventDefault();
			var $picker = $(this).closest(".immichPicker");
			pickers[$picker.data("picker")].groups.forEach(function(g) { filter[g.field] = []; });
			changed();
			fillPicker($picker);
		});
		$("#immichFilters").on("change", ".immichOption", function() {
			var d = $(this).data(), group = d.group, value = group.number ? Number(d.value) : String(d.value);
			var values = list(group.field).filter(function(v) { return String(v) != String(value); });
			if (this.checked) { values.push(value); if (!group.number && d.name != d.value) names[value] = d.name; }
			filter[group.field] = values;
			changed();
		});
		$(document).click(function(event) {
			if (!$(event.target).closest(".immichPicker").length) $("#immichFilters .immichPicker").removeClass("open");
		});
	});

	return { loaded: loaded, connectDone: connectDone, optionsDone: optionsDone, countDone: countDone, isImmich: isImmich };
})();

// Called from C# by name
function immichConnected(json) { immich.connectDone(json); }
function immichOptions(json) { immich.optionsDone(json); }
function immichCounted(json) { immich.countDone(json); }
