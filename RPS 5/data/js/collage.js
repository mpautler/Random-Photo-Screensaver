/**
 * Collage slides: photos are added to a layout one by one, instead of replacing each other with a transition.
 * CollagePlan.cs chooses the layout and says when a new one starts (settings "collage.layout" and "collage.board").
 **/
var collage = (function() {
	var ENTER = 900, QUICK = 200;
	var board = null;

	function rnd(min, max) { return min + Math.random() * (max - min); }
	function clamp(v, min, max) { return min > max ? (min + max) / 2 : Math.min(max, Math.max(min, v)); }
	function screen() { return { w: window.innerWidth, h: window.innerHeight }; }

	// The largest size with this ratio within w x h
	function fit(ratio, w, h) { return ratio > w / h ? { w: w, h: w / ratio } : { w: h * ratio, h: h }; }

	// Keeps a turned photo inside the screen
	function inside(box) {
		var s = screen(), turn = Math.abs(box.a) * Math.PI / 180;
		var halfW = (box.w * Math.cos(turn) + box.h * Math.sin(turn)) / 2 + s.w * 0.01, halfH = (box.h * Math.cos(turn) + box.w * Math.sin(turn)) / 2 + s.h * 0.01;
		box.x = clamp(box.x, halfW, s.w - halfW);
		box.y = clamp(box.y, halfH, s.h - halfH);
		return box;
	}

	// Tiles of the grid: [left, top, width, height] in units; turned for upright screens
	var templates = [
		{ cols: 3, rows: 2, tiles: [[0, 0, 1, 1], [1, 0, 1, 1], [2, 0, 1, 1], [0, 1, 1, 1], [1, 1, 1, 1], [2, 1, 1, 1]] },
		{ cols: 5, rows: 2, tiles: [[0, 0, 2, 1], [2, 0, 1, 1], [3, 0, 2, 1], [0, 1, 1, 1], [1, 1, 2, 1], [3, 1, 2, 1]] },
		{ cols: 3, rows: 3, tiles: [[0, 0, 2, 2], [2, 0, 1, 1], [2, 1, 1, 1], [0, 2, 1, 1], [1, 2, 1, 1], [2, 2, 1, 1]] },
		{ cols: 3, rows: 3, tiles: [[1, 1, 2, 2], [0, 0, 1, 1], [1, 0, 1, 1], [2, 0, 1, 1], [0, 1, 1, 1], [0, 2, 1, 1]] }
	];

	function tileBox(index) {
		var s = screen(), t = board.template, tile = t.tiles[index], upright = s.h > s.w, gap = Math.round(s.h * 0.006);
		var cols = upright ? t.rows : t.cols, rows = upright ? t.cols : t.rows;
		if (upright) tile = [tile[1], tile[0], tile[3], tile[2]];
		var w = s.w / cols, h = s.h / rows;
		return { x: (tile[0] + tile[2] / 2) * w, y: (tile[1] + tile[3] / 2) * h, w: tile[2] * w - gap, h: tile[3] * h - gap, a: 0 };
	}

	/**
	 * A layout has:
	 *  keep: the number of photos kept
	 *  border: white edge or film around the photo, as part of the screen's height
	 *  choose(print): decides what box() needs; returns the photo it replaces, if any
	 *  box(print, age): middle, size and angle; age 0 is the newest
	 *  from(box): what is different about it before it enters
	 **/
	var layouts = {
		// Prints scattered on a table
		table: {
			keep: 6, border: 0.013,
			choose: function(p) {
				var free = [0, 1, 2, 3, 4, 5].filter(function(i) { return !board.prints.some(function(o) { return o.place == i; }); });
				var old = free.length ? null : board.prints[0];
				p.place = old ? old.place : free[Math.floor(Math.random() * free.length)];
				p.a = rnd(-9, 9); p.dx = rnd(-0.06, 0.06); p.dy = rnd(-0.05, 0.05);
				return old;
			},
			box: function(p) {
				var s = screen(), cols = s.w >= s.h ? 3 : 2, w = s.w / cols, h = s.h / (6 / cols), size = fit(p.ratio, w * 1.12, h * 1.02);
				return inside({ x: w * (p.place % cols + 0.5 + p.dx), y: h * (Math.floor(p.place / cols) + 0.5 + p.dy), w: size.w, h: size.h, a: p.a });
			},
			from: function(box) { return { scale: 1.7, a: box.a + rnd(-20, 20) }; }
		},
		// Large photos on top of each other
		pile: {
			keep: 8, border: 0.015,
			choose: function(p) {
				// Each one a bit further round the middle, so the ones below stay partly visible
				var turn = board.count * 2.4;
				p.a = rnd(-11, 11); p.dx = Math.cos(turn) * 0.2 + rnd(-0.03, 0.03); p.dy = Math.sin(turn) * 0.13 + rnd(-0.02, 0.02);
			},
			box: function(p) {
				var s = screen(), size = fit(p.ratio, s.w * 0.56, s.h * 0.68);
				return inside({ x: s.w * (0.5 + p.dx), y: s.h * (0.5 + p.dy), w: size.w, h: size.h, a: p.a });
			},
			from: function(box) {
				var s = screen();
				return { x: box.x < s.w / 2 ? -box.w : s.w + box.w, a: box.a + rnd(-40, 40), opacity: 1 };
			}
		},
		// Edge to edge, cropped
		grid: {
			keep: 6, border: 0,
			choose: function(p) {
				function differs(tile) { var b = tileBox(tile); return Math.abs(Math.log(b.w / b.h / p.ratio)); }
				function best(list, tileOf) { return list.slice().sort(function(a, b) { return differs(tileOf(a)) - differs(tileOf(b)); })[0]; }
				var free = board.template.tiles.map(function(t, i) { return i; }).filter(function(i) { return !board.prints.some(function(o) { return o.place == i; }); });
				if (free.length) { p.place = best(free, function(i) { return i; }); return null; }
				// One of the older photos goes: the one whose place suits the new one best
				var old = best(board.prints.slice(0, 3), function(o) { return o.place; });
				p.place = old.place;
				return old;
			},
			box: function(p) { return tileBox(p.place); },
			from: function() { return { scale: 1.06 }; }
		},
		// A strip of film that moves along
		strip: {
			keep: 8, border: 0.06,
			choose: function() { },
			box: function(p) {
				var s = screen(), x = s.w * 0.98, i = board.prints.length - 1;
				for (; board.prints[i] != p; i--) x -= width(board.prints[i]);
				return { x: x - width(p) / 2, y: s.h / 2, w: width(p), h: s.h * 0.56, a: 0 };
				function width(o) { return Math.min(s.w * 0.94, (s.h * 0.56 - 2 * s.h * 0.06) * o.ratio + 2 * edge("strip")); }
			},
			from: function(box) { return { x: screen().w + box.w / 2, opacity: 1 }; }
		},
		// The newest one large, the ones before it small
		featured: {
			keep: 5, border: 0.006,
			choose: function() { },
			box: function(p, age) {
				var s = screen(), wide = s.w >= s.h, small = 0.24, size;
				if (age == 0) {
					size = wide ? fit(p.ratio, s.w * (0.97 - small), s.h * 0.95) : fit(p.ratio, s.w * 0.95, s.h * (0.97 - small));
					return { x: wide ? s.w * (1 - small) / 2 : s.w / 2, y: wide ? s.h / 2 : s.h * (1 - small) / 2, w: size.w, h: size.h, a: 0 };
				}
				size = wide ? fit(p.ratio, s.w * (small - 0.02), s.h * 0.23) : fit(p.ratio, s.w * 0.23, s.h * (small - 0.02));
				var along = (age - 0.5) / 4;
				return { x: wide ? s.w * (1 - small / 2) : s.w * along, y: wide ? s.h * along : s.h * (1 - small / 2), w: size.w, h: size.h, a: 0 };
			},
			from: function() { return { scale: 0.92 }; }
		}
	};

	// Film has its holes above and below, and only a thin line at the sides
	function edge(layout) { return layout == "strip" ? screen().h * 0.008 : screen().h * layouts[layout].border; }

	function draw(p, box, change) {
		var c = change || {}, border = screen().h * layouts[board.layout].border, side = edge(board.layout);
		var w = Math.max(1, box.w - 2 * side), h = Math.max(1, box.h - 2 * border), turned = p.turn % 180 != 0;
		p.el.css({
			left: (c.x == undefined ? box.x : c.x) - box.w / 2, top: box.y - box.h / 2, width: box.w, height: box.h,
			opacity: change ? c.opacity || 0 : 1,
			transform: "rotate(" + (c.a == undefined ? box.a : c.a) + "deg) scale(" + (c.scale || 1) + ")"
		});
		p.img.css({
			width: turned ? h : w, height: turned ? w : h, left: side + (w - (turned ? h : w)) / 2, top: border + (h - (turned ? w : h)) / 2,
			transform: "rotate(" + p.turn + "deg)", objectPosition: position(p, w, h)
		});
	}

	// Which part of a cropped photo shows: the faces, if Immich knows where they are, or else a little above the middle
	function position(p, w, h) {
		if (p.focus == null || p.turn % 360 != 0) return "50% 40%";
		var scale = Math.max(w / p.ratio, h), size = { w: scale * p.ratio, h: scale };
		function part(place, all, focus) { return all - place < 1 ? 50 : 100 * clamp((all * focus - place / 2) / (all - place), 0, 1); }
		return part(w, size.w, p.focus.x) + "% " + part(h, size.h, p.focus.y) + "%";
	}

	function arrange() {
		var last = board.prints.length - 1;
		board.prints.forEach(function(p, i) { draw(p, layouts[board.layout].box(p, last - i)); });
	}

	function leave(p, delay, time) {
		var i = board.prints.indexOf(p);
		if (i >= 0) board.prints.splice(i, 1);
		setTimeout(function() { p.el.css("opacity", 0); setTimeout(function() { p.el.remove(); }, time); }, delay);
	}

	function setTurn(p, turn) {
		p.turn = ((turn || 0) % 360 + 360) % 360;
		p.ratio = p.turn % 180 != 0 ? 1 / p.natural : p.natural;
	}

	function add(img, settings) {
		var isNew = !board || board.id != settings["collage.board"] || !board.el.is($("#rolodex .card:visible").last());
		var time = settings.animated == "true" ? ENTER : QUICK;
		if (isNew) {
			var layout = layouts[settings["collage.layout"]] ? settings["collage.layout"] : "table";
			board = { id: settings["collage.board"], layout: layout, prints: [], count: 0, template: templates[getRandomInt(0, templates.length)],
				el: $("<div class='card stretch collage'></div>").addClass("collage-" + layout).hide() };
			$("#rolodex").append(board.el);
		}
		var kind = layouts[board.layout];
		var p = { img: $(img), natural: img.naturalWidth / img.naturalHeight, src: img.getAttribute("src"),
			focus: settings["focus.x"] == undefined ? null : { x: settings["focus.x"], y: settings["focus.y"] } };
		setTurn(p, settings["exifRotate"]);
		p.el = $("<div class='print'></div>").append(img).css("transition-duration", "0s");
		var old = kind.choose(p);
		if (old) leave(old, time, time);
		board.prints.push(p);
		board.count++;
		while (board.prints.length > kind.keep) leave(board.prints[0], 0, time);
		$(".newest", board.el).removeClass("newest");
		board.el.append(p.el.addClass("newest"));
		// Which photo the keys are about, after going to it with a key
		board.el.toggleClass("chosen", settings["byUser"] == true);
		var box = kind.box(p, 0);
		if (isNew) {
			draw(p, box);
			board.el.show("fade", time);
			leaveOnly(board.el);
		} else {
			draw(p, box, kind.from(box));
			$("#rolodex .card").not(board.el).each(function() { if (this.compareDocumentPosition(board.el[0]) & Node.DOCUMENT_POSITION_FOLLOWING) $(this).remove(); });
		}
		p.el[0].offsetWidth; // so that it moves from here
		board.prints.forEach(function(o) { o.el.add(o.img).css("transition-duration", time + "ms"); });
		arrange();
		showDetails(settings);
	}

	return {
		// The photo is loaded and decoded before it enters; one that is overtaken by a newer one is dropped
		load: function(source, settings, seq) {
			var img = document.createElement("img");
			img.crossOrigin = "anonymous";
			img.style.imageOrientation = settings["upright"] ? "from-image" : "none";
			img.onerror = function() { mediaFailed(img); };
			$("#collageLoading").append(img); // in the page, as its size depends on image-orientation
			img.src = source;
			function ready() {
				if (seq < $("#rolodex").data("shownSeq") || !img.naturalWidth || !img.naturalHeight) return $(img).remove();
				$("#rolodex").data("shownSeq", seq);
				add(img, settings);
			}
			img.decode().then(ready, ready);
		},
		isShown: function() { return board != null && board.el.is($("#rolodex .card:visible").last()); },
		rotate: function(turn) {
			var p = board.prints[board.prints.length - 1];
			if (!p) return;
			setTurn(p, Number(turn));
			arrange();
		},
		// Deleted or retired
		remove: function(source) {
			if (!board) return;
			board.prints.filter(function(p) { return p.src == source; }).forEach(function(p) { leave(p, 0, QUICK); });
			if (board.prints.length) arrange();
		},
		resize: function() { if (board) arrange(); }
	};
})();

// Called from C# by name
function removeFromCollage(source) { collage.remove(source); }
