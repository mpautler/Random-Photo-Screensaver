/**
 * Define some test files for offline testing (Use modern browser with WebView2)
 **/
if (typeof(window.chrome) === "undefined" || typeof(window.chrome.webview) === "undefined" || typeof(window.chrome.webview.hostObjects) === "undefined" || typeof(window.chrome.webview.hostObjects.monitor) === "undefined") {
	var i = 0;
	var a = new Array(
		{
			"source": "F:\\photos\\Wales 2003\\Angel\\thumbs\\2787 Angel In The Making.jpg",
			"settings":{"animated": "true", "mediatype": "image"}
		},
		{
			"source": "F:\\photos\\Wales 2003\\Angel\\2789 Angel Halo.jpg",
			"settings":{
				"effect":'{"effect":"fade", "duration":1000}',
				"metadata": "no meta","animated": "true", "mediatype": "image"
			}
		},
		{
			"source": "F:\\photos\\Wales 2003\\Angel\\2788 Angel.jpg",
			"settings":{
				"effect":'{"effect":"fade", "duration":1000}',
				"metadata": "no meta","animated": "true", "mediatype": "image"
			}
		},
		{
			"source": "F:\\photos\\2014\\20140106 Big waves at Porthcawl lighthouse\\SX33381 Waves at Porthcawl lighthouse.jpg",
			"settings":{
				"path.root": "F:\\photos\\",
				"path.subfolders": "2014\\20140106 Big waves at Porthcawl lighthouse\\",
				"path.filename": "SX33381 Waves at Porthcawl lighthouse",
				"path.extension": ".jpg",
				"stretchSmallImages":true,
				"mediatype":"image",
				"width":3648,
				"imageShadow":true,
				"animated":"true",
				"effect":'{"effect":"panzoom", "duration":1000}',
				"play.interval":10000,
				"fitToDimension":"width",
				"height":2736,
				"ignoreFit":false,
				"resizeRatio":1,
				"metadata":"no\nmeta",
				"backgroundImage":true,"fitTo":"cover"
			}
		},
		{
			"source": "F:\\tests\\video\\FZ006251 Duck diving Tufted duckling (Aythya fuligula) diving.mp4",
			"settings":{
				"stretchSmallImages":true,
				"mediatype":"video",
				"imageShadow":true,
				"animated":"true",
				"effect":'{"effect":"slide", "direction":"down", "duration":1000}',
				"play.interval":10000,
				"metadata":"Vid",
				"backgroundImage":true,"fitTo":"contain",
				"play.interval":"10000",
			}
		},
		{
			"source": "F:\\tests\\panorama\\9227-9230 Wide view of the castle.jpg",
			"settings":{"metadata": "no meta","animated": "true", "mediatype": "image"}
		},
		{
			"source": "F:\\tests\\panorama\\7517-7522 View.jpg",
			"settings":{"metadata": "no meta","animated": "true", "mediatype": "image", "pano": true, "pano.top": 29, "pano.left": -1920, "pano.width": 3360, "pano.height":842 }
		},
		{
			"source": "F:\\photos\\Wales 2003\\Brecon Beacons\\thumbs\\1942.jpg",
			"settings":'{"metadata": "no meta","animated": "true", "mediatype": "image"}'
		},
		{
			"source": "F:\\photos\\Wales 2003\\Angel\\2788 Angel.jpg",
			"settings":'{"metadata": "no meta","animated": "true", "mediatype": "image"}'
		},
		{
			"source": "F:\\photos\\2014\\20140201 Reel Big Fish and Less Than Jake\\20140201_212242 Reel Big Fish - Nirvana.mp4",
			"settings":'{"metadata": "no meta","animated": "true", "mediatype": "video"}'
		}
	);

	window.onclick = function() {
		i++;
		if (i >= a.length) i = 0;
		showImage(a[i]["source"], a[i]["source"], a[i]["settings"]);
	}
}

if (!String.prototype.endsWith) {
	String.prototype.endsWith = function (searchString, position) {
		var subjectString = this.toString();
		if (position === undefined || position > subjectString.length) {
			position = subjectString.length;
		}
		position -= searchString.length;
		var lastIndex = subjectString.indexOf(searchString, position);
		return lastIndex !== -1 && lastIndex === position;
	}
}

function getStyleSheet(stylesheet) {
	for(i = 0; i < document.styleSheets.length; i++){
		if (document.styleSheets[i].href.endsWith(stylesheet)) return document.styleSheets[i];
	}
	return undefined;
}

function getStyleSheetRule(stylesheet, selector) {
	sheet = getStyleSheet("monitor.css"); // styles defined on page
	if (sheet != undefined && sheet.cssRules != undefined) {
		for(i = 0; i < sheet.cssRules.length; i++){
			if (selector == sheet.cssRules[i].selectorText) return sheet.cssRules[i];
		}
	}
	return undefined;
}

// Returns a random integer between min (included) and max (excluded)
// Using Math.round() will give you a non-uniform distribution!
function getRandomInt(min, max) {
	return Math.floor(Math.random() * (max - min)) + min;
}

// Returns a random float between min (included) and max (excluded)
function getRandomFloat(min, max) {
	return Math.random() * (max - min) + min;
}


function setVisibility(id, visibility) {
	if (visibility) {
	} else {
	}
}

function downloadProgressIndicator(progress)  {
	$('.downloadProgress').width(progress + "%");
}

// What is shown in the corners (the On screen tab of the settings; OnScreenLayout.cs)
var onScreen = (function() {
	var fixed = { filename: "#filename", clock: "#clock", status: "#indexprogress" };
	var off = {}, values = {}, message = "", lines = [];

	// Items: [{ id, at: corner, join: on the same line as the item before it in that corner }]
	function setLayout(json) {
		for (var id in fixed) $("#unplaced").append($(fixed[id]));
		$(".corner").empty();
		lines = [];
		var last = {};
		JSON.parse(json).forEach(function(entry) {
			if (!last[entry.at] || !entry.join) {
				last[entry.at] = $("<div class='line info'></div>").appendTo("#" + entry.at);
				lines.push(last[entry.at]);
			}
			last[entry.at].append(fixed[entry.id] ? $(fixed[entry.id]) : $("<span class='quickMetadata'></span>").attr("data-item", entry.id));
		});
		fill();
	}

	function showItems(newValues, newMessage) {
		values = newValues || {};
		message = newMessage || "";
		fill();
	}

	function fill() {
		$(".corner .quickMetadata").each(function() { this.innerHTML = values[$(this).data("item")] || ""; });
		if (message) $(".corner .quickMetadata").first().text(message);
		update();
	}

	function isOff(item) { return off[item.hasClass("quickMetadata") ? "#quickMetadata" : "#" + item.attr("id")]; }

	function isEmpty(item) {
		// Parts of the filename can be switched off
		var text = item.is("#filename") ? item.children().filter(function() { return this.style.display != "none"; }).text() : item.text();
		return $.trim(text) == "";
	}

	// Hides what is off or empty, and puts " | " between what is left on a line
	function update() {
		lines.forEach(function(line) {
			line.children(".separator").remove();
			var shown = 0;
			line.children().each(function() {
				var item = $(this), show = !isOff(item) && !isEmpty(item);
				item.toggle(show);
				if (show && shown++ > 0) item.before("<span class='separator'> | </span>");
			});
			line.toggle(shown > 0);
		});
	}

	// "#quickMetadata" (all photo details), "#filename", "#clock" or "#indexprogress" on this monitor
	function show(id, visible) {
		off[id] = !visible;
		update();
	}

	return { setLayout: setLayout, showItems: showItems, update: update, show: show,
		handles: function(id) { return id == "#quickMetadata" || id == "#filename" || id == "#clock" || id == "#indexprogress"; },
		isOn: function(id) { return !off[id]; } };
})();

// Called from C# by name
function setLayout(json) { onScreen.setLayout(json); }
function showItems(json, message) { onScreen.showItems(JSON.parse(json), message); }

function toggle(id, visibility) {
	if (onScreen.handles(id)) {
		onScreen.show(id, visibility == undefined ? !onScreen.isOn(id) : String(visibility).toLowerCase() == "true");
		return onScreen.isOn(id) ? "true" : "false";
	}
	if (visibility == undefined) {
			$(id).toggle();
	} else switch(visibility.toLowerCase()) {
		case "true":
			$(id).show();
		break;
		case "false":
			$(id).hide();
		break;
	}
	onScreen.update(); // parts of the filename
	if ($(id).is(":visible")) return "true";
	else return "false";
}

function show(id) {
	$(id).show();
}

function hide(id) {
	$(id).hide();
}

function setBackgroundColour(colour) {
	cssRule = getStyleSheetRule(null, "html, .card");
	if (cssRule != undefined && cssRule.style != undefined) {
		cssRule.style.backgroundColor = colour;
	}
}

// identify monitor nr
function identify() {
	$("#identify").stop(true, true);
	$("#identify").show();
	$("#identify").fadeOut(5000);
}

function beep() {
		var snd = new Audio("data:audio/wav;base64,//uQRAAAAWMSLwUIYAAsYkXgoQwAEaYLWfkWgAI0wWs/ItAAAGDgYtAgAyN+QWaAAihwMWm4G8QQRDiMcCBcH3Cc+CDv/7xA4Tvh9Rz/y8QADBwMWgQAZG/ILNAARQ4GLTcDeIIIhxGOBAuD7hOfBB3/94gcJ3w+o5/5eIAIAAAVwWgQAVQ2ORaIQwEMAJiDg95G4nQL7mQVWI6GwRcfsZAcsKkJvxgxEjzFUgfHoSQ9Qq7KNwqHwuB13MA4a1q/DmBrHgPcmjiGoh//EwC5nGPEmS4RcfkVKOhJf+WOgoxJclFz3kgn//dBA+ya1GhurNn8zb//9NNutNuhz31f////9vt///z+IdAEAAAK4LQIAKobHItEIYCGAExBwe8jcToF9zIKrEdDYIuP2MgOWFSE34wYiR5iqQPj0JIeoVdlG4VD4XA67mAcNa1fhzA1jwHuTRxDUQ//iYBczjHiTJcIuPyKlHQkv/LHQUYkuSi57yQT//uggfZNajQ3Vmz+Zt//+mm3Wm3Q576v////+32///5/EOgAAADVghQAAAAA//uQZAUAB1WI0PZugAAAAAoQwAAAEk3nRd2qAAAAACiDgAAAAAAABCqEEQRLCgwpBGMlJkIz8jKhGvj4k6jzRnqasNKIeoh5gI7BJaC1A1AoNBjJgbyApVS4IDlZgDU5WUAxEKDNmmALHzZp0Fkz1FMTmGFl1FMEyodIavcCAUHDWrKAIA4aa2oCgILEBupZgHvAhEBcZ6joQBxS76AgccrFlczBvKLC0QI2cBoCFvfTDAo7eoOQInqDPBtvrDEZBNYN5xwNwxQRfw8ZQ5wQVLvO8OYU+mHvFLlDh05Mdg7BT6YrRPpCBznMB2r//xKJjyyOh+cImr2/4doscwD6neZjuZR4AgAABYAAAABy1xcdQtxYBYYZdifkUDgzzXaXn98Z0oi9ILU5mBjFANmRwlVJ3/6jYDAmxaiDG3/6xjQQCCKkRb/6kg/wW+kSJ5//rLobkLSiKmqP/0ikJuDaSaSf/6JiLYLEYnW/+kXg1WRVJL/9EmQ1YZIsv/6Qzwy5qk7/+tEU0nkls3/zIUMPKNX/6yZLf+kFgAfgGyLFAUwY//uQZAUABcd5UiNPVXAAAApAAAAAE0VZQKw9ISAAACgAAAAAVQIygIElVrFkBS+Jhi+EAuu+lKAkYUEIsmEAEoMeDmCETMvfSHTGkF5RWH7kz/ESHWPAq/kcCRhqBtMdokPdM7vil7RG98A2sc7zO6ZvTdM7pmOUAZTnJW+NXxqmd41dqJ6mLTXxrPpnV8avaIf5SvL7pndPvPpndJR9Kuu8fePvuiuhorgWjp7Mf/PRjxcFCPDkW31srioCExivv9lcwKEaHsf/7ow2Fl1T/9RkXgEhYElAoCLFtMArxwivDJJ+bR1HTKJdlEoTELCIqgEwVGSQ+hIm0NbK8WXcTEI0UPoa2NbG4y2K00JEWbZavJXkYaqo9CRHS55FcZTjKEk3NKoCYUnSQ0rWxrZbFKbKIhOKPZe1cJKzZSaQrIyULHDZmV5K4xySsDRKWOruanGtjLJXFEmwaIbDLX0hIPBUQPVFVkQkDoUNfSoDgQGKPekoxeGzA4DUvnn4bxzcZrtJyipKfPNy5w+9lnXwgqsiyHNeSVpemw4bWb9psYeq//uQZBoABQt4yMVxYAIAAAkQoAAAHvYpL5m6AAgAACXDAAAAD59jblTirQe9upFsmZbpMudy7Lz1X1DYsxOOSWpfPqNX2WqktK0DMvuGwlbNj44TleLPQ+Gsfb+GOWOKJoIrWb3cIMeeON6lz2umTqMXV8Mj30yWPpjoSa9ujK8SyeJP5y5mOW1D6hvLepeveEAEDo0mgCRClOEgANv3B9a6fikgUSu/DmAMATrGx7nng5p5iimPNZsfQLYB2sDLIkzRKZOHGAaUyDcpFBSLG9MCQALgAIgQs2YunOszLSAyQYPVC2YdGGeHD2dTdJk1pAHGAWDjnkcLKFymS3RQZTInzySoBwMG0QueC3gMsCEYxUqlrcxK6k1LQQcsmyYeQPdC2YfuGPASCBkcVMQQqpVJshui1tkXQJQV0OXGAZMXSOEEBRirXbVRQW7ugq7IM7rPWSZyDlM3IuNEkxzCOJ0ny2ThNkyRai1b6ev//3dzNGzNb//4uAvHT5sURcZCFcuKLhOFs8mLAAEAt4UWAAIABAAAAAB4qbHo0tIjVkUU//uQZAwABfSFz3ZqQAAAAAngwAAAE1HjMp2qAAAAACZDgAAAD5UkTE1UgZEUExqYynN1qZvqIOREEFmBcJQkwdxiFtw0qEOkGYfRDifBui9MQg4QAHAqWtAWHoCxu1Yf4VfWLPIM2mHDFsbQEVGwyqQoQcwnfHeIkNt9YnkiaS1oizycqJrx4KOQjahZxWbcZgztj2c49nKmkId44S71j0c8eV9yDK6uPRzx5X18eDvjvQ6yKo9ZSS6l//8elePK/Lf//IInrOF/FvDoADYAGBMGb7FtErm5MXMlmPAJQVgWta7Zx2go+8xJ0UiCb8LHHdftWyLJE0QIAIsI+UbXu67dZMjmgDGCGl1H+vpF4NSDckSIkk7Vd+sxEhBQMRU8j/12UIRhzSaUdQ+rQU5kGeFxm+hb1oh6pWWmv3uvmReDl0UnvtapVaIzo1jZbf/pD6ElLqSX+rUmOQNpJFa/r+sa4e/pBlAABoAAAAA3CUgShLdGIxsY7AUABPRrgCABdDuQ5GC7DqPQCgbbJUAoRSUj+NIEig0YfyWUho1VBBBA//uQZB4ABZx5zfMakeAAAAmwAAAAF5F3P0w9GtAAACfAAAAAwLhMDmAYWMgVEG1U0FIGCBgXBXAtfMH10000EEEEEECUBYln03TTTdNBDZopopYvrTTdNa325mImNg3TTPV9q3pmY0xoO6bv3r00y+IDGid/9aaaZTGMuj9mpu9Mpio1dXrr5HERTZSmqU36A3CumzN/9Robv/Xx4v9ijkSRSNLQhAWumap82WRSBUqXStV/YcS+XVLnSS+WLDroqArFkMEsAS+eWmrUzrO0oEmE40RlMZ5+ODIkAyKAGUwZ3mVKmcamcJnMW26MRPgUw6j+LkhyHGVGYjSUUKNpuJUQoOIAyDvEyG8S5yfK6dhZc0Tx1KI/gviKL6qvvFs1+bWtaz58uUNnryq6kt5RzOCkPWlVqVX2a/EEBUdU1KrXLf40GoiiFXK///qpoiDXrOgqDR38JB0bw7SoL+ZB9o1RCkQjQ2CBYZKd/+VJxZRRZlqSkKiws0WFxUyCwsKiMy7hUVFhIaCrNQsKkTIsLivwKKigsj8XYlwt/WKi2N4d//uQRCSAAjURNIHpMZBGYiaQPSYyAAABLAAAAAAAACWAAAAApUF/Mg+0aohSIRobBAsMlO//Kk4soosy1JSFRYWaLC4qZBYWFRGZdwqKiwkNBVmoWFSJkWFxX4FFRQWR+LsS4W/rFRb/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////VEFHAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAU291bmRib3kuZGUAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAMjAwNGh0dHA6Ly93d3cuc291bmRib3kuZGUAAAAAAAAAACU=");
		snd.play();
}

// identify monitor nr
function showInfo(info, fade) {
	document.getElementById("showinfo").innerHTML = info;
	$("#showinfo").stop(true, true);
	if (fade.toLowerCase() == "true") {
		$("#showinfo").stop().show().fadeOut(5000);
	} else {
		$("#showinfo").show();
	}
	return true;
}

function showPriorityInfo(info, fade) {
	document.getElementById("showpriorityinfo").innerHTML = info;
	$("#showpriorityinfo").stop(true, true);
	if (fade.toLowerCase() == "true") {
		$("#showpriorityinfo").stop().show().fadeOut(5000);
	} else {
		$("#showpriorityinfo").show();
	}
}

function showUpdateInfo(info) {
	document.getElementById("updateinfomessage").innerHTML = info;
	$("#updateinfo").stop(true, true);
	$("#updateinfo").show("blind", "direction:up");
	return true;
}

function hideUpdateInfo(info) {
	$("#updateinfo").hide("blind", "direction:down");
	return true;
}


function showIndexProgress(info) {
	try {
		document.getElementById("indexprogress").innerHTML = info;
		onScreen.update();
	} catch(e) {
	}
}

function setImageRotation(deg, scale) {
	if (collage.isShown()) return collage.rotate(deg);
	$(".card .image").last().attr("style", "transform:rotate(" + deg + "deg) scale(" + scale + ");");
}

// Media the browser can't decode (e.g. .avi/.wmv/.mpg, which IE played through the Windows Media Player
// ActiveX control, or JPEG XR images): let the host skip to the next item instead of showing a blank slide.
function mediaFailed(element) {
	if (typeof(window.external.jsMediaFailed) !== "undefined") {
		window.external.jsMediaFailed(element.getAttribute("src"));
	}
}

if(typeof getVideoHTML5 != 'function'){
	function getVideoHTML5(source, settings) {
		var stretch = "";
		if (settings.stretchSmallVideos) stretch = " stretch";
		html = '<video class="video media' + stretch + '" src="' + source + '" onerror="mediaFailed(this)" autoplay';
		if (settings.loop) html += ' loop';
		if (settings.mute) html += ' muted';
		if (settings.showcontrols) html += ' controls';
		html += '></video>';
		return html;
	}
}

function getStartPosition(duration, interval, settings) {
	if (settings["videosPlay"] == "clip") {
		if (duration > interval) return getRandomFloat(0, duration - interval);
	} else {
		if (interval < duration) {
			if (typeof(window.external.jsOverrideTimerInterval) !== "undefined") {
				window.external.jsOverrideTimerInterval(duration);
			}
		}
	}
	return false;
}

if(typeof getVideoHTML5OnLoaded != 'function'){
	function getVideoHTML5OnLoaded(source, settings) {
		$('.video').on('loadedmetadata', function() {
			var interval = settings["play.interval"] / 1000;
			var start = getStartPosition(this.duration, interval, settings);
			if (start != false) this.currentTime = start;
		});
	}
}

// Fix video pausing after show animation completes
// https://forum.jquery.com/topic/video-stops-when-using-effect-on-show
var videoFixEvents = ["abort", "canplay", "canplaythrough", "durationchange", "emptied", "ended",
    "error", "loadeddata", "loadedmetadata", "loadstart", "pause", "play", "playing",
    "progress", "ratechange", "readystatechange", "seeked", "seeking", "stalled",
    "suspend", "x-timeupdate", "volumechange", "waiting"];

function showImage(source, displayPath, settings) {
	//prompt("settings", settings);
	if (typeof settings == "string") settings = JSON.parse(settings);

	var html = '';
	//var stretch = false;
	if (settings.mediatype == undefined) settings.mediatype = "image";
	if (settings["collage.layout"] && settings.mediatype == "image") return collage.load(source, settings, ++showImageSeq);

	switch(settings.mediatype) {
		case "image":
			//if (settings.stretchSmallImages) stretch = true;
			mainStyle = '';
			mainClasses = '';
			coverStyle = '';
			coverClasses = '';

			if ((settings.exifRotate != undefined && settings.exifRotate != 0) || (settings.resizeRatio != undefined && settings.resizeRatio != 1)) {
				if (settings.exifRotate == undefined) settings.exifRotate = 0;
				if (settings.resizeRatio == undefined) settings.resizeRatio = 1;
				if (settings.resizeRatioCover == undefined) settings.resizeRatioCover = 1;
				mainStyle='transform:rotate(' + settings.exifRotate + 'deg)';
				if (!settings["smallUnstretchedImage"]) { // && (settings["pano"] != undefined || settings["pano"] == false)) {
					if (settings["pano"] == undefined || settings["pano"] == false) {
						mainStyle += ' scale(' + settings.resizeRatio + ');';
					}
				} else mainStyle+=';';
				coverStyle='transform:rotate(' + settings.exifRotate + 'deg) scale(' + settings.resizeRatioCover + ');';
			}
			if (settings["pano"] != undefined && settings["pano"] == true) {
				//stretch = false;
				mainClasses += 'pano ';
				coverClasses += 'pano ';
				mainStyle +=  'width: ' + settings["pano.width"] + 'px;'+
											'height: ' + settings["pano.height"] + 'px;'+
											'left: ' + settings["pano.left"] + 'px;'+
											'top: ' + settings["pano.top"] + 'px;'
				coverStyle += 'width: ' + settings["pano.cover.width"] + 'px;'+
											'height: ' + settings["pano.cover.height"] + 'px;'+
											'left: ' + settings["pano.cover.left"] + 'px;'+
											'top: ' + settings["pano.cover.top"] + 'px;'
			}
			if (settings["imageShadow"]) {
				mainClasses += 'imageShadow ';
			}
			coverClasses += "cover2" + settings["fitToDimension"];
			coverClasses += " ";

			html = '';
			// Background image covering entire screen (don't show for cover image)
			if (settings["backgroundImage"] && settings["fitTo"] != "cover") {
				html += '<img ';
				if (settings["upright"]) coverStyle += 'image-orientation:from-image;';
				if (coverStyle != '') html += 'style="' + coverStyle + '"';
				// Use source directly - it may be a file:// path (legacy) or https:// virtual host URL (WebView2)
				html += 'class="image background ' + coverClasses + 'media" crossorigin="anonymous" src="' + source + '"/>';
			}
			if (settings["fitTo"] == "cover") {
				mainStyle = coverStyle;
				mainClasses = coverClasses;
			}

			// Immich photos: the page turns them upright (others are turned by the app, see image-orientation in monitor.css)
			if (settings["upright"]) mainStyle += (mainStyle != '' && mainStyle.slice(-1) != ';' ? ';' : '') + 'image-orientation:from-image;';

			// Main image
			html += '<img ';
			if (mainStyle != '') html += 'style="' + mainStyle + '"';
			// Use source directly - it may be a file:// path (legacy) or https:// virtual host URL (WebView2)
			html += 'class="image front ' + mainClasses +'media" crossorigin="anonymous" onerror="mediaFailed(this)" src="' + source + '"/>';
		break;
		case "video":
			html = getVideoHTML5(source, settings);
		break;
	}
	var card = $("<div class='card stretch'>" + html + "</div>").hide();
	var seq = ++showImageSeq;
	$("#rolodex").append(card);
	if (settings.mediatype == "video") getVideoHTML5OnLoaded(source, settings);

	// Fix video pausing after show animation completes
	if (settings.mediatype == "video") $("video",card).on(videoFixEvents.join(" "), function (e) { }).one("suspend pause",function(){this.play()})
	var effect = "";
	var movement = null;
	if (settings.animated == "true" && settings.effect != undefined) {
		effect = JSON.parse(settings.effect);
		if (effect.effect == "panzoom") {
			// Each photo has its own movement, so the one that leaves goes on moving as it did
			if (settings["panzoom.from"]) {
				$(".front", card).addClass("wholeScreen");
				movement = [settings["panzoom.from"], settings["panzoom.to"]];
			} else {
				movement = ["from", "to"].map(function(end) {
					return "scale(" + settings["panzoom.scale." + end] + ") " + settings["panzoom.offset." + end] + settings["panzoom.rotate"];
				});
			}
			effect.effect = "fade";
		}
	}
	// Start the transition once the photo is loaded and decoded, so the previous photo stays on screen until then
	// (the transition used to start straight away: an empty card, with the image's shadow as a grey dot in the
	// middle, until a large photo had loaded). Videos start as before.
	var images = settings.mediatype == "image" ? $("img", card).get() : [];
	var loaded = Promise.all(images.map(function (img) {
		return img.decode ? img.decode().catch(function () { }) : Promise.resolve(); // a photo that fails still shows (mediaFailed)
	}));
	var giveUp = new Promise(function (resolve) { setTimeout(resolve, maxImageWaitMs); });
	Promise.race([loaded, giveUp]).then(function () { revealCard(card, seq, effect, movement, settings); });
}

// Each showImage call; a photo that finishes loading after a newer one was shown (keys pressed quickly) is dropped
var showImageSeq = 0;
// Show the next card anyway if its photo hasn't loaded by then
var maxImageWaitMs = 15000;

function revealCard(card, seq, effect, movement, settings) {
	if (seq < $("#rolodex").data("shownSeq")) {
		card.remove();
		return;
	}
	$("#rolodex").data("shownSeq", seq);
	if (movement) {
		$(".front", card)[0].animate([{ transform: movement[0] }, { transform: movement[1] }],
			{ duration: settings["panzoom.interval"] * 1000, direction: "alternate", iterations: Infinity });
	}
	if (settings.animated == "true" && settings.effect != undefined) card.show(effect);
	else card.show("fade", 250);
	leaveOnly(card);
	showDetails(settings);
}

// Removes the cards before this one, except the one it covers during the transition
function leaveOnly(card) {
	// Keep only the photo on screen now (shown under the transition); older cards and photos still loading
	// from earlier key presses go. Cards loading for later key presses stay.
	// (descendants, not siblings: some jQuery UI effects wrap the card while they run)
	var cards = $("#rolodex .card"), older = cards.slice(0, cards.index(card)), current = older.filter(":visible").last();
	older.not(current).remove();

	if (current.length) {
		first = current;
		if ($(first.get(0).childNodes[0]).hasClass("video")) {
			if(typeof first.get(0).childNodes[0].pause === 'function') {
				//Pausing doesn't work, video sound is continued on showImage exit
				first.get(0).childNodes[0].pause();
				first.remove();
			}
		}
	}
}

// The filename and photo details in the corners
function showDetails(settings) {
	$("#filename .root")[0].innerHTML = settings["path.root"];
	$("#filename .subfolders")[0].innerHTML = settings["path.subfolders"];
	$("#filename .filename")[0].innerHTML = settings["path.filename"];
	$("#filename .extension")[0].innerHTML = settings["path.extension"];
	onScreen.showItems(settings["items"], settings["metadataMessage"]);
}

function resize() {
	height = window.innerHeight;
	document.getElementById("identify").setAttribute("style", "font-size:" + (height*0.9) + "px; line-height:" + (height*0.9) + "px");
}

function setClockType(type) {
	clockType = type;
	onScreen.show("#clock", clockType != "no" && clockType != "none");
}

function setClockFormat(format) {
	clockFormat = format;
	clockTick();
	onScreen.update();
}

var startTime = new moment();
var clockType = "current";
var clockFormat = "HH:mm:ss";
var clockTimer = null;
// One update loop: setClockFormat (called again by T) restarts it instead of adding another
function clockTick() {
	if (clockTimer) clearTimeout(clockTimer);
	//window.onclick();
	var m = new moment();
	if (clockType == "elapsed") {
		document.getElementById('clock').innerHTML = m.subtract(startTime).format(clockFormat.replace("\n", "<br/>"));
	} else { // current
		document.getElementById('clock').innerHTML = m.format(clockFormat.replace("\n", "<br/>"));
	}
	clockTimer = setTimeout(clockTick, 100);
}

window.onresize = function() {
	resize();
	collage.resize();
}

$(function(){
	$(".closeX").click(function() {
		$(this).parent().hide("blind", "direction:down");
	});
});

window.onload = function() {
	resize();
	// In RPS the clock starts when the app sets its type and format (defaultShowHide), so the page never shows the
	// default format first. The filename and clock start empty for the same reason.
	// The host object is registered before navigation, so it exists by onload. (The window.external shim is
	// injected from NavigationCompleted, i.e. after onload, so it cannot be used for this check.)
	if (typeof(window.chrome) === "undefined" || typeof(window.chrome.webview) === "undefined" || typeof(window.chrome.webview.hostObjects) === "undefined" || typeof(window.chrome.webview.hostObjects.monitor) === "undefined") {
		setBackgroundColour("#000000");
		clockTick();
		setLayout('[{"id":"filename","at":"topLeft"},{"id":"clock","at":"topRight"}]');
	} else {
		$(".info").each(function() {
			if ($(this).text().substr(0,1) == "#" && $(this).text().substr(-1, 1) == "#") $(this).text("");
		});
	}
}

