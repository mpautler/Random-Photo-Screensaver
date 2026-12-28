/**
 * On screen tab: what the slides show in which corner.
 *
 * The layout is saved as one JSON setting, onScreen (OnScreenLayout.cs): a list of { id, at: corner, join: on the same
 * line as the item before it in that corner }. The controls here have the class noSetting: they are not settings of
 * their own. The filename, clock and status line always keep a place in the layout; they are off when they are switched
 * off on every monitor.
 **/
var onScreenEditor = (function() {
	var corners = [["topLeft", "Top left"], ["topRight", "Top right"], ["bottomLeft", "Bottom left"], ["bottomRight", "Bottom right"]];
	// Switched per monitor, and the corner each has if the layout doesn't say (as in OnScreenLayout.cs)
	var fixed = { filename: "topLeft", clock: "topRight", status: "bottomLeft" };
	var layout = [], selected = null;

	function row(id) { return $("#onScreenItems [data-item=" + id + "]"); }
	function entry(id) { return layout.filter(function(e) { return e.id == id; })[0]; }
	function inCorner(at) { return layout.filter(function(e) { return e.at == at; }); }

	// Whether the photo source in use has this item at all
	function applies(id) {
		return !row(id).hasClass($("body").hasClass("source-immich") ? "foldersOnly" : "immichOnly");
	}

	// ---- the switches per monitor ----

	function monitors() { return $("[id^=showFilenameM]").map(function() { return this.id.replace("showFilenameM", ""); }).get(); }

	function isOn(id) {
		return monitors().some(function(m) {
			if (id == "clock") return !$("#noClockM" + m).prop("checked");
			return $((id == "filename" ? "#showFilenameM" : id == "status" ? "#showIndexProgressM" : "#showQuickMetadataM") + m).prop("checked");
		});
	}

	function switchAll(id, on) {
		monitors().forEach(function(m) {
			var name = id == "clock" ? (on ? "#currentClockM" : "#noClockM") : id == "filename" ? "#showFilenameM" : id == "status" ? "#showIndexProgressM" : "#showQuickMetadataM";
			$(name + m).prop("checked", id == "clock" ? true : on).trigger("change"); // saves it and shows it on the slides
		});
	}

	function shown(id) { return !!entry(id) && applies(id) && isOn(id); }

	// ---- changing the layout ----

	function read() {
		var saved = [];
		try { saved = JSON.parse($("#onScreen").val() || "[]"); } catch (e) { }
		layout = (Array.isArray(saved) ? saved : []).filter(function(e) { return e && row(e.id).length == 1; });
		for (var id in fixed) if (!entry(id)) layout.push({ id: id, at: fixed[id], join: false });
	}

	function save() {
		$("#onScreen").val(JSON.stringify(layout));
		settingChanged($("#onScreen")[0]);
		show();
	}

	function take(id) {
		var e = entry(id);
		if (!e) return;
		var rest = inCorner(e.at), next = rest[rest.indexOf(e) + 1];
		if (next && next.join && !e.join) next.join = false; // the next one now starts the line
		layout.splice(layout.indexOf(e), 1);
	}

	function place(id, at) {
		if (at == "") {
			if (fixed[id]) switchAll(id, false); // keeps its corner for the F and T keys
			else take(id);
		} else {
			if (!entry(id) || entry(id).at != at) {
				take(id);
				// Short things that belong together go on one line (shutter speed, aperture, ISO)
				var before = inCorner(at).pop(), group = row(id).data("line");
				layout.push({ id: id, at: at, join: !!before && !!group && row(before.id).data("line") == group });
			}
			if (!isOn(id)) switchAll(id, true);
		}
		selected = shown(id) ? id : null;
		save();
	}

	// Swaps places with the item shown before or after it; the lines keep their shape
	function move(step) {
		var list = shownWith();
		var a = entry(selected), b = list[list.indexOf(a) + step];
		if (!b) return;
		var id = a.id;
		a.id = b.id;
		b.id = id;
		save();
	}

	// ---- showing it ----

	function sample(id) {
		if (id == "dateTaken") return $("#quickMetadataDateFormat option:selected").text();
		if (id == "filename") return $(".pathParts label:not(" + ($("body").hasClass("source-immich") ? ".foldersOnly" : ".immichOnly") + ") input:checked").map(function() { return $(this).data("sample"); }).get().join("") || "(no parts chosen)";
		return String(row(id).data("sample"));
	}

	// The entries after the item shown before the selected one, up to the selected one: on one line if all are joined
	// (there can be items that are off in between)
	function sinceBefore(list) {
		var all = inCorner(entry(selected).at), before = list[list.indexOf(entry(selected)) - 1];
		return all.slice(all.indexOf(before) + 1, all.indexOf(entry(selected)) + 1);
	}

	function shownWith() { return inCorner(entry(selected).at).filter(function(e) { return shown(e.id); }); }

	function show() {
		if (selected && !shown(selected)) selected = null;
		$("#onScreenItems [data-item]").each(function() {
			var id = $(this).data("item");
			$("select[data-place]", this).val(shown(id) ? entry(id).at : "");
			$(this).toggleClass("selected", id == selected);
		});
		corners.forEach(function(corner) {
			var $corner = $("#onScreenSample [data-corner=" + corner[0] + "]").empty(), $line = null, last = null;
			inCorner(corner[0]).forEach(function(e) {
				// (an item that is off can be the start of a line, as on the slides)
				if (!$line || !e.join) { $line = $("<div class='sampleLine'/>").appendTo($corner); last = null; }
				if (!shown(e.id)) return;
				if (last) $line.append(document.createTextNode(" | "));
				last = $("<a href='#' class='sampleItem'/>").attr("data-sample-item", e.id).attr("title", row(e.id).find(".name").text())
					.toggleClass("selected", e.id == selected).toggleClass("clock", e.id == "clock").text(sample(e.id)).appendTo($line);
			});
		});
		var list = selected ? shownWith() : [], at = selected ? list.indexOf(entry(selected)) : -1;
		$("#onScreenSelected").toggle(!!selected);
		$("#onScreenHint").toggle(!selected);
		if (selected) {
			$("#onScreenSelected .itemName").text(row(selected).find(".name").text());
			$("#onScreenEarlier").toggleClass("disabled", at <= 0);
			$("#onScreenLater").toggleClass("disabled", at < 0 || at >= list.length - 1);
			$("#onScreenJoin").prop("checked", at > 0 && sinceBefore(list).every(function(e) { return e.join; })).prop("disabled", at <= 0);
		}
	}

	$(function() {
		$("#onScreenItems [data-item]").each(function() {
			var $select = $("<select class='noSetting' data-place='1'/>").attr("aria-label", "Place of " + $(".name", this).text()).append($("<option value=''/>").text("Off"));
			corners.forEach(function(c) { $select.append($("<option/>").val(c[0]).text(c[1])); });
			$(this).append($select);
		});
		$("#onScreenItems").on("change", "select[data-place]", function() { place($(this).closest("[data-item]").data("item"), this.value); });
		$("#onScreenSample").on("click", ".sampleItem", function(event) {
			event.preventDefault();
			selected = $(this).data("sample-item");
			show();
		});
		$("#onScreenEarlier").click(function(event) { event.preventDefault(); if (selected) move(-1); });
		$("#onScreenLater").click(function(event) { event.preventDefault(); if (selected) move(1); });
		$("#onScreenOff").click(function(event) { event.preventDefault(); if (selected) place(selected, ""); });
		$("#onScreenJoin").change(function() {
			if (!selected) return;
			if (this.checked) sinceBefore(shownWith()).forEach(function(e) { e.join = true; });
			else entry(selected).join = false;
			save();
		});
		$("#quickMetadataDateFormat, .pathParts input").change(show);
		$("#tabOnscreen").on("change", ".multimonitor input", show);
		// The F, N and T keys in the slideshow switch things too
		$(window).focus(show);
		$("#tabs li").click(show);
	});

	// The settings were filled in (persistantConfigLoaded), or another photo source was chosen
	return { loaded: function() { read(); show(); }, show: show };
})();
