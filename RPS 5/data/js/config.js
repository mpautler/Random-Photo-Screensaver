// Modified from: http://stackoverflow.com/questions/901115/how-can-i-get-query-string-values-in-javascript
function getQueryStrings(a) {
	if (typeof(a) == "undefined" || a == "") a = window.location.search.substr(1).split('&');
	var b = {};
	for (var i = 0; i < a.length; ++i)
	{
			var p=a[i].split('=', 2);
			if (p.length == 1)
					b[p[0]] = "";
			else
					b[p[0]] = decodeURIComponent(p[1].replace(/\+/g, " "));
	}
	return b;
}

// Check if running in WebView2 with host object
if (typeof(window.chrome) === "undefined" || typeof(window.chrome.webview) === "undefined" || typeof(window.chrome.webview.hostObjects) === "undefined" || typeof(window.chrome.webview.hostObjects.config) === "undefined") {
	if (parent.window.location.href == location.href) {
		redirect = location.href.replace("abdownloads/rps/data/config.html", "random-photo-screensaver/configuration/");
		if (redirect != location.href) location.href = redirect;
	}
}


var NaturalText = {
	"contains": "Containing",
	"begin": "Begining with",
	"ends": "Ending with",
	"equals": "Equals",
	"less": "Less than",
	"greater": "Greater than",
	"currentFilter": "~currentFilter~"
}

NaturalText[null] = "...";

var Filters = function() {
	this.filters = [];
	this.currentFilter = 0;
	this.editorCount = 0;
	this.columns = false;
}

filters = new Filters();

var FilterLine = function (clude, column, match, value, connect) {
	this.clude = clude; // exclude, include
	this.column = column;
	this.match = match; // depends on type
	this.value = value;
	this.connect = connect; // and, or
};

var Filter = function(name, filterLines) {
	this.name = name;
	this.filterLines = filterLines;
}

function initFilters() {
	var data;
	if (typeof(window.external.jsGetFilters)=== "undefined") {
		data = JSON.parse('{"filters":[{"name":"~currentFilter~","filterLines":[{"clude":"include","column":"path","match":"contains","value":"jenni","connect":"and"},{"clude":"exclude","column":"path","match":"contains","value":"marijn","connect":"and"}]},{"name":"Marijn and Jenni","filterLines":[{"clude":"include","column":"path","match":"contains","value":"jenni","connect":"and"},{"clude":"exclude","column":"path","match":"contains","value":"marijn","connect":"and"}]},{"name":"Panoramas","filterLines":[{"clude":"include","column":"filename","match":"contains","value":"pano","connect":"and"}]},{"name":"Small files","filterLines":[{"clude":"include","column":"size","match":"less","value":"100000","connect":"and"}]},{"name":"Wallpaper","filterLines":[{"clude":"include","column":"filename","match":"contains","value":"-","connect":"and"}]}],"currentFilter":0,"editorCount":1,"columns":{"id":{"type":"INTEGER PRIMARY KEY AUTOINCREMENT","filterInfo":{"name":"","searchable":false,"varType":0},"index":true,"unique":true,"searchable":false},"path":{"type":"TEXT UNIQUE","filterInfo":{"name":"paths","searchable":true,"varType":0},"index":true,"unique":true,"searchable":false},"parentpath":{"type":"TEXT","filterInfo":{"name":"parent paths","searchable":true,"varType":0},"index":true,"unique":false,"searchable":false},"filename":{"type":"TEXT","filterInfo":{"name":"filenames","searchable":true,"varType":0},"index":true,"unique":false,"searchable":false},"created":{"type":"DATETIME","filterInfo":{"name":"created date","searchable":true,"varType":2},"index":true,"unique":false,"searchable":false},"modified":{"type":"DATETIME","filterInfo":{"name":"modified date","searchable":true,"varType":2},"index":true,"unique":false,"searchable":false},"size":{"type":"INTEGER","filterInfo":{"name":"size","searchable":true,"varType":1},"index":true,"unique":false,"searchable":false},"metainfoindexed":{"type":"INTEGER DEFAULT 0","filterInfo":{"name":"","searchable":false,"varType":0},"index":false,"unique":false,"searchable":false},"all":{"type":"TEXT","filterInfo":{"name":"metadata","searchable":true,"varType":0},"index":false,"unique":false,"searchable":false},"width":{"type":"TEXT","filterInfo":{"name":"width","searchable":true,"varType":1},"index":false,"unique":false,"searchable":false},"height":{"type":"TEXT","filterInfo":{"name":"height","searchable":true,"varType":1},"index":false,"unique":false,"searchable":false},"area":{"type":"DATETIME","filterInfo":{"name":"area","searchable":true,"varType":1},"index":false,"unique":false,"searchable":false}}}');
	} else {
		// Called from persistantConfigLoaded: the settings are loaded after the page (window.onload ran too early and
		// got nothing, so the filters were lost and the empty list was saved over them on close)
		var stored;
		try {
			stored = window.external.jsGetFilters();
		} catch(e) {
			return false; // settings not readable: filters.loaded stays false so they aren't saved over
		}
		if (stored != null && stored !== "") {
			try {
				data = JSON.parse(stored);
			} catch(e) {
				data = null;
			}
		}
		if (data == null) data = { filters: [] }; // never saved (or unreadable): start empty
	}
	// Create filter object from data
	try {
		filters.filters = Array.isArray(data.filters) ? data.filters : [];
		if (filters.findKey(NaturalText.currentFilter) == undefined) filters.add(new Filter(NaturalText.currentFilter, []));
		filters.edit(NaturalText.currentFilter);
		filters.showFilterList();
	} catch(e) {
	}
	filters.loaded = true;
	return true;
}

FilterLine.prototype.getEditorValues = function(id) {
	this.clude = $("#clude_" + id).first().val();
	this.column = $("#column_" + id).val();

	// By the column's type (the line's setText/setNumeral class), not by which list is visible: on another tab neither
	// is, and saving on close stored the match as null
	if ($("#l_" + id).hasClass("setNumeral")) {
		this.match = $("#match_numeral_" + id).val();
	} else {
		this.match = $("#match_text_" + id).val();
	}

	this.value = $("#value_" + id).val();
	if ($("#connect_and_" + id).prop('checked')) this.connect = "and";
	else this.connect = "or";
	return this;
}

function getSqlFilter(filterName) {
	var key = filters.findKey(filterName);
	return filters.asSql(filters.filters[key]);
}

/** The filters to save; null (keep the saved ones) if they were never loaded into the page. */
function getJsonFilters() {
	if (!filters.loaded) return null;
	filters.saveCurrentFilter(NaturalText.currentFilter);
	// The column list is the program's, not a setting: don't store it
	return JSON.stringify({ filters: filters.filters, currentFilter: filters.currentFilter, editorCount: filters.editorCount, columns: false });
}

Filters.prototype.asText = function(filter) {
	var s = "";
//	columns =
	for(var i = 0; i < filter.filterLines.length; i++) {
		s += filter.filterLines[i].clude + " <strong>" + this.getColumns()[filter.filterLines[i].column].filterInfo.name + "</strong> " + NaturalText[filter.filterLines[i].match].toLowerCase() + " <strong>'" + filter.filterLines[i].value + "'</strong>";
		if (i < filter.filterLines.length-1) {
			s += " " + filter.filterLines[i].connect + " ";
		}
	}
	s = s.charAt(0).toUpperCase() + s.substr(1);
	return s + ".";
}

/**
 * A date as the start of the stored date text: "2019", "2019-06" or "2019-06-15" (accepts 2019/6/15, 2019.06.15 ...).
 * Null if it isn't a date.
 */
function datePrefix(value) {
	var m = String(value == null ? "" : value).trim().match(/^(\d{4})(?:[\-\/.](\d{1,2})(?:[\-\/.](\d{1,2}))?)?$/);
	if (!m) return null;
	var p = m[1];
	if (m[2] !== undefined) {
		if (+m[2] < 1 || +m[2] > 12) return null;
		p += "-" + ("0" + m[2]).slice(-2);
		if (m[3] !== undefined) {
			if (+m[3] < 1 || +m[3] > 31) return null;
			p += "-" + ("0" + m[3]).slice(-2);
		}
	}
	return p;
}

/**
 * Date filter line: compares the start of the date with the year, month or day given, so "= 2019" is any day in
 * 2019, "< 2019-06" is before June 2019 and "> 2019" is from 2020. Date taken falls back to the modified date.
 * (Dates are stored as text: comparing with an unquoted 2019-06-15 compared with the number 1998.)
 */
function dateFilterSql(column, match, value) {
	var expr = column == "taken" ? "COALESCE(NULLIF(`taken`,''), `modified`)" : "`" + column + "`";
	var p = datePrefix(value);
	if (p == null) return expr + " = '" + String(value == null ? "" : value).replace(/'/g, "''") + "'";
	var compare = match == "less" ? "<" : (match == "greater" ? ">" : "=");
	return "substr(" + expr + ",1," + p.length + ") " + compare + " '" + p + "'";
}

Filters.prototype.asSql = function(filter) {
	var s = "";
	columns = this.getColumns();
//	prompt("", JSON.stringify(columns));
	for(var i = 0; i < filter.filterLines.length; i++) {
		filterInfo = columns[filter.filterLines[i].column].filterInfo;

/// ToDo Special selects:
//
//	Similar time of year:
//		Current week across all years:
//			select * from filenodes where strftime('%W', `modified`) = strftime('%W', 'now')
//		+/- ## days across all years

// select * from filenodes where not size < 50000
// select * from filenodes where not path LIKE '%marijn%'
		//s +=  + "</strong> " + NaturalText[filter.filterLines[i].match].toLowerCase() + " <strong>'" + filter.filterLines[i].value + "'</strong>";

		if (filterInfo.varType != 1) {
			if (filter.filterLines[i].clude == "exclude") s += " NOT ";
			if (filterInfo.varType != 3) s += "`" + filter.filterLines[i].column + "`";
		}
		switch(filterInfo.varType) {
			case 3:
				s += dateFilterSql(filter.filterLines[i].column, filter.filterLines[i].match, filter.filterLines[i].value);
			break;
			case undefined:
			break;
			case 0:
				var start = "%";
				var end = "%";
				switch(filter.filterLines[i].match) {
					case "begin": start = ''; break;
					case "ends": end = ''; break;
				}
				// ToDo: Escape filter.filterLines[i].value

				s += " LIKE '" + start + sqlite_escape_string(filter.filterLines[i].value) + end + "' ESCAPE '\\'";
				//s += " LIKE '" + start + sqlite_escape_string(filter.filterLines[i].value) + end + "'";
				//s += " LIKE '" + start + filter.filterLines[i].value + end + "'";
			break;
			case 1:
				s += " " + filter.filterLines[i].value + " ";
			break;
			default:
				var compare;
				switch(filter.filterLines[i].match) {
					case "less": compare = "<"; break;
					case "greater": compare = ">"; break;
					default: compare = "="; break;
				}
				s += " " + compare + " " + filter.filterLines[i].value;

			break;
		}

		//if (this.getColumns()[filter.filterLines[i].column].filterInfo.

		if (i < filter.filterLines.length-1) {
			s += " " + filter.filterLines[i].connect.toUpperCase() + " ";
		}
	}
	return s;
}

Filters.prototype.setFilterListValue = function(filterName) {
	$("#wallpaperSourceFilterValue").val(filterName);
	$("#wallpaperSourceFilterDropdown").val(filterName);
	var key = filters.findKey(filterName);
	if (key != undefined) {
		$("#wallpaperSourceFilterSQL").val(this.asSql(filters.filters[key]));
		//alert($("#wallpaperSourceFilterSQL").val());
	}
}

Filters.prototype.showFilterList = function() {
	$("#filters").empty();
	$("#wallpaperSourceFilterDropdown").empty();
	var selected = "";
	for(var i = 0; i < filters.filters.length; i++) {
		var currentFilter = "";
		if (filters.filters[i].name == NaturalText.currentFilter) currentFilter = " currentFilter";
		else {
			var selected = "";
			if ($("#wallpaperSourceFilterValue").val() == filters.filters[i].name) selected = " selected";
			//$("#wallpaperSourceFilterDropdown").append($("<option/>").addClass("filter" + currentFilter).attr("value", filters.filters[i].name).html(filters.filters[i].name));
			$("#wallpaperSourceFilterDropdown").append($('<option class="' + currentFilter + '" value="' + filters.filters[i].name + '"' + selected + ">" + filters.filters[i].name + "</option>"));
		}
		$("#filters")
			.append($("<div/>").addClass("filter" + currentFilter)
				.append($("<div/>").addClass("actions").attr("data-name", filters.filters[i].name).html('<a class="selectFilter button" title="Set this filter as current filter. Remember to click \'Apply filter\'!" href="#">Select</a> <a class="addFilter button" title="Add to current filter list. Remember to click \'Apply filter\'!" href="#">Add</a> <a class="removeFilter button" title="Remove filter" href="#">X</a>'))
				.append($("<div/>").addClass("name").html(filters.filters[i].name))
				.append($("<div/>").addClass("content").html(this.asText(filters.filters[i])))
				//.append($("<div/>").addClass("sql").html(this.asSql(filters.filters[i])))
			)
		;
		$(".button").button()
	}

	$(".selectFilter, .addFilter").click(function() {
		filters.edit($(this).parent().attr("data-name"), !$(this).hasClass("addFilter"));
		$("#filterName").val($(this).parent().attr("data-name"));
		settingChanged($("#filterName")[0]);
		if ($("#useFilter").prop("checked")) applyFilter();
	});

	$(".removeFilter").click(function() {
		filters.remove($(this).parent().attr("data-name"));
	});

	var key = filters.findKey($("#wallpaperSourceFilterValue").val());
	if (key != undefined) {
		$("#wallpaperSourceFilterSQL").val(filters.asSql(filters.filters[key]));
		//alert($("#wallpaperSourceFilterSQL").val());
	}

}

Filters.prototype.getColumns = function() {
	if (this.columns == false) {
		if (typeof(window.external.jsGetFilterColumns) !== "undefined") {
			//prompt("", window.external.jsGetFilterColumns());
			this.columns = JSON.parse(window.external.jsGetFilterColumns());
		} else {
			this.columns = JSON.parse('			{"id":{"type":"INTEGER PRIMARY KEY AUTOINCREMENT","filterInfo":{"name":"","searchable":false,"varType":0},"index":true,"unique":true,"searchable":false},"path":{"type":"TEXT UNIQUE","filterInfo":{"name":"paths","searchable":true,"varType":0},"index":true,"unique":true,"searchable":false},"parentpath":{"type":"TEXT","filterInfo":{"name":"parent paths","searchable":true,"varType":0},"index":true,"unique":false,"searchable":false},"filename":{"type":"TEXT","filterInfo":{"name":"filenames","searchable":true,"varType":0},"index":true,"unique":false,"searchable":false},"created":{"type":"DATETIME","filterInfo":{"name":"created date","searchable":true,"varType":3},"index":true,"unique":false,"searchable":false},"modified":{"type":"DATETIME","filterInfo":{"name":"modified date","searchable":true,"varType":3},"index":true,"unique":false,"searchable":false},"size":{"type":"INTEGER","filterInfo":{"name":"size","searchable":true,"varType":2},"index":true,"unique":false,"searchable":false},"metainfoindexed":{"type":"INTEGER DEFAULT 0","filterInfo":{"name":"","searchable":false,"varType":0},"index":false,"unique":false,"searchable":false},"all":{"type":"TEXT","filterInfo":{"name":"metadata","searchable":true,"varType":0},"index":false,"unique":false,"searchable":false},"width":{"type":"TEXT","filterInfo":{"name":"width","searchable":true,"varType":2},"index":false,"unique":false,"searchable":false},"height":{"type":"TEXT","filterInfo":{"name":"height","searchable":true,"varType":2},"index":false,"unique":false,"searchable":false},"area":{"type":"DATETIME","filterInfo":{"name":"area","searchable":true,"varType":2},"index":false,"unique":false,"searchable":false},"raw":{"filterInfo":{"name":"raw SQL","searchable":true}}}');
		}
	}
	this.columns.raw = {
		"filterInfo": {
			"name": "raw SQL",
			"searchable": true,
			"varType": 1
		}
	}
	return this.columns;
};

Filters.prototype.add = function(filter) {
	this.filters.push(filter);
}

Filters.prototype.findKey = function(name) {
	for (var i = 0; i < this.filters.length; i++) {
		if (name == this.filters[i].name) return i;
	}
	return undefined;
}

Filters.prototype.saveCurrentFilter = function(key) {
	var filterLines = [];
	for(var i = 1; i <= this.editorCount; i++) {
		var line = new FilterLine();
		filterLines.push(line.getEditorValues(i));
	}
	var id = filters.findKey(key);
	if (id == undefined) {
		filters.add(new Filter(key, filterLines));
	} else {
		filters.filters[id] = new Filter(key, filterLines);
	}
	filters.showFilterList();
}

Filters.prototype.remove = function(name) {
	this.currentFilter = this.findKey(name);
	if (this.currentFilter == undefined) {
		alert("Filter '" + name + "' not found.");
		return undefined;
	} else {
		this.filters.splice(this.currentFilter, 1);
		filters.showFilterList();
	}
}

Filters.prototype.edit = function(name, reset) {
	if (reset == undefined) reset = true;
	this.currentFilter = this.findKey(name);
	if (this.currentFilter == undefined) {
		alert("Filter '" + name + "' not found.");
		return undefined;
	}
	if (reset) {
		$("#filterLines").empty();
		this.editorCount = 0;
	}
//	$("#filterNrLines").val(this.filters[key].filterLines.length);
	for(var i = 0; i < this.filters[this.currentFilter].filterLines.length; i++) {
		this.editorAddLine(this.filters[this.currentFilter].filterLines[i]);
	}
	this.currentFilter = this.findKey(NaturalText.currentFilter);
}

Filters.prototype.editorRemoveLine = function(removeId) {
//	$("#fl_" + removeId).remove();
	var filterLines = [];
	$("#fl_" + removeId).remove();
	for(var i = parseInt(removeId)+1; i <= this.editorCount; i++) {
		var line = new FilterLine();
		filterLines.push(line.getEditorValues(i));
		$("#fl_" + i).remove();
	}

	this.editorCount = removeId-1;
	for(var i = 0; i < filterLines.length; i++) {
		this.editorAddLine(filterLines[i]);
	}
}

Filters.prototype.editorAddLine = function(line) {
	this.editorCount++;

	var $columnSelect = $("<select>")
		.attr("id", "column_" + this.editorCount)
		.attr("data-id", this.editorCount)
		.addClass("columns text ui-button ui-widget ui-state-default ui-corner-all ui-button-text-only");

	columns = filters.getColumns();

	for(var key in columns) {
		var value = columns[key];
		if (columns[key].filterInfo.searchable) {
			$columnSelect.append($("<option value='" + key + "' class='column vt" + columns[key].filterInfo.varType + "'>" + columns[key].filterInfo.name + "</option>"));
		}
	}

	var $newFilterLine = $("<div/>")
		.attr("id", "fl_" + this.editorCount)
		.addClass("filterLine")
		.append($("<div/>").addClass("line").attr("id", "l_" + this.editorCount)
			.append($("<select id='clude_" + this.editorCount + "' class='clude ui-button ui-widget ui-state-default ui-corner-all ui-button-text-only'><option value='include'>Include</option><option value='exclude'>Exclude</option></select>"))
			.append($columnSelect)
			.append($("<select id='match_text_" + this.editorCount + "' class='ui-button ui-widget ui-state-default ui-corner-all ui-button-text-only match isText'>"
									 + "<option value='contains'>" + NaturalText.contains + "</option>"
									 + "<option value='begin'>" + NaturalText.begin + "</option>"
									 + "<option value='ends'>" + NaturalText.ends + "</option>"
								+ "</select>")
			)
			.append($("<select id='match_numeral_" + this.editorCount + "' class='ui-button ui-widget ui-state-default ui-corner-all ui-button-text-only match isNumeral'>"
									 + "<option value='equals'>" + NaturalText.equals + "</option>"
									 + "<option value='less'>" + NaturalText.less + "</option>"
									 + "<option value='greater'>" + NaturalText.greater + "</option>"
								+ "</select>")
			)
			.append($("<input type='text' id='value_" + this.editorCount + "' value='' class='value'/>"))
			.append($("<a data-id='" + this.editorCount + "' class='remove_line' title='Delete dimension' href='#'>[X]</a>"))
		)
		.append($("<div class='connect'><label for='connect_and_" + this.editorCount + "'><input type='radio' id='connect_and_" + this.editorCount + "' name='connect_" + this.editorCount + "' value='and' checked/> and</label><label for='connect_or_" + this.editorCount + "'><input type='radio' id='connect_or_" + this.editorCount + "' name='connect_" + this.editorCount + "' value='or'/> or</label></div>")
	);

	//$newFilterLine.insertBefore($("#add_filter"));
	$("#filterLines").append($newFilterLine);

	if (typeof(line) != "undefined") {
		$("#clude_" + this.editorCount, $newFilterLine).val(line.clude);
		$("#column_" + this.editorCount, $newFilterLine).val(line.column);
		$("#match_text_" + this.editorCount, $newFilterLine).val(line.match);
		$("#match_numeral_" + this.editorCount, $newFilterLine).val(line.match);
		$("#value_" + this.editorCount, $newFilterLine).val(line.value);
		if (line.connect == "and") $("#connect_and_" + this.editorCount, $newFilterLine).prop('checked', true);
		else $("#connect_or_" + this.editorCount, $newFilterLine).prop('checked', true);
	}

	$(".remove_line", $newFilterLine).click(function() {
		filters.editorRemoveLine($(this).attr("data-id"));
	});

	$("#l_" + this.editorCount + " .columns").change(function() {
		$("#l_" + $(this).attr("data-id")).removeClass();
		var match = "Text";
		if (columns[this.value].filterInfo.varType >= 2) match = "Numeral";
		if (columns[this.value].filterInfo.varType == 1) match = "RawSQL";
		$("#l_" + $(this).attr("data-id")).addClass("line set" + match);
	});

	$("#l_" + this.editorCount + " .columns").change();
	$("#filterNrLines").val($("#filtersSection .filterLine").length-1);
	settingChanged($("#filterNrLines")[0]);
};

// Source: http://stackoverflow.com/questions/7744912/making-a-javascript-string-sql-friendly
function sqlite_escape_string(str) {
	return str.replace(/'/g, "''").replace(/[\0\x08\x09\x1a\n\r_\\\%]/g, function (char) {
		switch (char) {
			case "\0":
				return "\\0";
			case "\x08":
				return "\\b";
			case "\x09":
				return "\\t";
			case "\x1a":
				return "\\z";
			case "\n":
				return "\\n";
			case "\r":
				return "\\r";
			case "_":
			case "\\":
			case "%":
				return "\\"+char; // prepends a backslash to backslash, percent,
													// and double/single quotes
		}
	});
}

function beep() {
	if (typeof Audio !== "undefined") {
		var snd = new Audio("data:audio/wav;base64,//uQRAAAAWMSLwUIYAAsYkXgoQwAEaYLWfkWgAI0wWs/ItAAAGDgYtAgAyN+QWaAAihwMWm4G8QQRDiMcCBcH3Cc+CDv/7xA4Tvh9Rz/y8QADBwMWgQAZG/ILNAARQ4GLTcDeIIIhxGOBAuD7hOfBB3/94gcJ3w+o5/5eIAIAAAVwWgQAVQ2ORaIQwEMAJiDg95G4nQL7mQVWI6GwRcfsZAcsKkJvxgxEjzFUgfHoSQ9Qq7KNwqHwuB13MA4a1q/DmBrHgPcmjiGoh//EwC5nGPEmS4RcfkVKOhJf+WOgoxJclFz3kgn//dBA+ya1GhurNn8zb//9NNutNuhz31f////9vt///z+IdAEAAAK4LQIAKobHItEIYCGAExBwe8jcToF9zIKrEdDYIuP2MgOWFSE34wYiR5iqQPj0JIeoVdlG4VD4XA67mAcNa1fhzA1jwHuTRxDUQ//iYBczjHiTJcIuPyKlHQkv/LHQUYkuSi57yQT//uggfZNajQ3Vmz+Zt//+mm3Wm3Q576v////+32///5/EOgAAADVghQAAAAA//uQZAUAB1WI0PZugAAAAAoQwAAAEk3nRd2qAAAAACiDgAAAAAAABCqEEQRLCgwpBGMlJkIz8jKhGvj4k6jzRnqasNKIeoh5gI7BJaC1A1AoNBjJgbyApVS4IDlZgDU5WUAxEKDNmmALHzZp0Fkz1FMTmGFl1FMEyodIavcCAUHDWrKAIA4aa2oCgILEBupZgHvAhEBcZ6joQBxS76AgccrFlczBvKLC0QI2cBoCFvfTDAo7eoOQInqDPBtvrDEZBNYN5xwNwxQRfw8ZQ5wQVLvO8OYU+mHvFLlDh05Mdg7BT6YrRPpCBznMB2r//xKJjyyOh+cImr2/4doscwD6neZjuZR4AgAABYAAAABy1xcdQtxYBYYZdifkUDgzzXaXn98Z0oi9ILU5mBjFANmRwlVJ3/6jYDAmxaiDG3/6xjQQCCKkRb/6kg/wW+kSJ5//rLobkLSiKmqP/0ikJuDaSaSf/6JiLYLEYnW/+kXg1WRVJL/9EmQ1YZIsv/6Qzwy5qk7/+tEU0nkls3/zIUMPKNX/6yZLf+kFgAfgGyLFAUwY//uQZAUABcd5UiNPVXAAAApAAAAAE0VZQKw9ISAAACgAAAAAVQIygIElVrFkBS+Jhi+EAuu+lKAkYUEIsmEAEoMeDmCETMvfSHTGkF5RWH7kz/ESHWPAq/kcCRhqBtMdokPdM7vil7RG98A2sc7zO6ZvTdM7pmOUAZTnJW+NXxqmd41dqJ6mLTXxrPpnV8avaIf5SvL7pndPvPpndJR9Kuu8fePvuiuhorgWjp7Mf/PRjxcFCPDkW31srioCExivv9lcwKEaHsf/7ow2Fl1T/9RkXgEhYElAoCLFtMArxwivDJJ+bR1HTKJdlEoTELCIqgEwVGSQ+hIm0NbK8WXcTEI0UPoa2NbG4y2K00JEWbZavJXkYaqo9CRHS55FcZTjKEk3NKoCYUnSQ0rWxrZbFKbKIhOKPZe1cJKzZSaQrIyULHDZmV5K4xySsDRKWOruanGtjLJXFEmwaIbDLX0hIPBUQPVFVkQkDoUNfSoDgQGKPekoxeGzA4DUvnn4bxzcZrtJyipKfPNy5w+9lnXwgqsiyHNeSVpemw4bWb9psYeq//uQZBoABQt4yMVxYAIAAAkQoAAAHvYpL5m6AAgAACXDAAAAD59jblTirQe9upFsmZbpMudy7Lz1X1DYsxOOSWpfPqNX2WqktK0DMvuGwlbNj44TleLPQ+Gsfb+GOWOKJoIrWb3cIMeeON6lz2umTqMXV8Mj30yWPpjoSa9ujK8SyeJP5y5mOW1D6hvLepeveEAEDo0mgCRClOEgANv3B9a6fikgUSu/DmAMATrGx7nng5p5iimPNZsfQLYB2sDLIkzRKZOHGAaUyDcpFBSLG9MCQALgAIgQs2YunOszLSAyQYPVC2YdGGeHD2dTdJk1pAHGAWDjnkcLKFymS3RQZTInzySoBwMG0QueC3gMsCEYxUqlrcxK6k1LQQcsmyYeQPdC2YfuGPASCBkcVMQQqpVJshui1tkXQJQV0OXGAZMXSOEEBRirXbVRQW7ugq7IM7rPWSZyDlM3IuNEkxzCOJ0ny2ThNkyRai1b6ev//3dzNGzNb//4uAvHT5sURcZCFcuKLhOFs8mLAAEAt4UWAAIABAAAAAB4qbHo0tIjVkUU//uQZAwABfSFz3ZqQAAAAAngwAAAE1HjMp2qAAAAACZDgAAAD5UkTE1UgZEUExqYynN1qZvqIOREEFmBcJQkwdxiFtw0qEOkGYfRDifBui9MQg4QAHAqWtAWHoCxu1Yf4VfWLPIM2mHDFsbQEVGwyqQoQcwnfHeIkNt9YnkiaS1oizycqJrx4KOQjahZxWbcZgztj2c49nKmkId44S71j0c8eV9yDK6uPRzx5X18eDvjvQ6yKo9ZSS6l//8elePK/Lf//IInrOF/FvDoADYAGBMGb7FtErm5MXMlmPAJQVgWta7Zx2go+8xJ0UiCb8LHHdftWyLJE0QIAIsI+UbXu67dZMjmgDGCGl1H+vpF4NSDckSIkk7Vd+sxEhBQMRU8j/12UIRhzSaUdQ+rQU5kGeFxm+hb1oh6pWWmv3uvmReDl0UnvtapVaIzo1jZbf/pD6ElLqSX+rUmOQNpJFa/r+sa4e/pBlAABoAAAAA3CUgShLdGIxsY7AUABPRrgCABdDuQ5GC7DqPQCgbbJUAoRSUj+NIEig0YfyWUho1VBBBA//uQZB4ABZx5zfMakeAAAAmwAAAAF5F3P0w9GtAAACfAAAAAwLhMDmAYWMgVEG1U0FIGCBgXBXAtfMH10000EEEEEECUBYln03TTTdNBDZopopYvrTTdNa325mImNg3TTPV9q3pmY0xoO6bv3r00y+IDGid/9aaaZTGMuj9mpu9Mpio1dXrr5HERTZSmqU36A3CumzN/9Robv/Xx4v9ijkSRSNLQhAWumap82WRSBUqXStV/YcS+XVLnSS+WLDroqArFkMEsAS+eWmrUzrO0oEmE40RlMZ5+ODIkAyKAGUwZ3mVKmcamcJnMW26MRPgUw6j+LkhyHGVGYjSUUKNpuJUQoOIAyDvEyG8S5yfK6dhZc0Tx1KI/gviKL6qvvFs1+bWtaz58uUNnryq6kt5RzOCkPWlVqVX2a/EEBUdU1KrXLf40GoiiFXK///qpoiDXrOgqDR38JB0bw7SoL+ZB9o1RCkQjQ2CBYZKd/+VJxZRRZlqSkKiws0WFxUyCwsKiMy7hUVFhIaCrNQsKkTIsLivwKKigsj8XYlwt/WKi2N4d//uQRCSAAjURNIHpMZBGYiaQPSYyAAABLAAAAAAAACWAAAAApUF/Mg+0aohSIRobBAsMlO//Kk4soosy1JSFRYWaLC4qZBYWFRGZdwqKiwkNBVmoWFSJkWFxX4FFRQWR+LsS4W/rFRb/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////VEFHAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAU291bmRib3kuZGUAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAMjAwNGh0dHA6Ly93d3cuc291bmRib3kuZGUAAAAAAAAAACU=");
		snd.play();
	}
}

// Called from C# when config form is first shown.
function initFancyTreeFolder() {
	$("#foldersFancyTree").fancytree({
		extensions: ["menu", "rps"/*"excludedSubfolders"/*, "filter"*/],
		checkbox: true,
		selectMode: 3,
		source: function() {
			if (typeof(window.external.getInitialFoldersJSON) !== "undefined") {
				return JSON.parse(window.external.getInitialFoldersJSON(0));
			} else {
				return $.getJSON("./js/fileSystemExample.json");
			}
		},
		lazyLoad: function(event, data) {
			this.fixSelection3 = true;
			if (typeof(window.external.getFolderJSON) !== "undefined") {
				var json = window.external.getFolderJSON(getFullPathFromFancytreeNode(data.node));
				data.result = JSON.parse(json);
			} else {
				data.result = $.getJSON("./js/fileSystemExample.json");
			}
		},
		loadChildren: function(event, ctx) {
			if (this.fixSelection3) {
				ctx.node.fixSelection3AfterClick();
			}
			updateExcludedFolders(ctx);
		},
		select: function(event, data) {
			// Get a list of all selected nodes, and convert to a key array:
			var selKeys = $.map(data.tree.getSelectedNodes(), function(node){
				return node.key;
			});
			$("#echoSelection3").text(selKeys.join(", "));

			// Get a list of all selected TOP nodes
			//var selRootNodes = ;
			// ... and convert to a key array:
			var selRootKeys = $.map(data.tree.getSelectedNodes(true), function(node){
				return node.key;
			});

			//$("#echoSelectionRootKeys3").text(selRootKeys.join(", "));
			//$("#echoSelectionRoots3").text(selRootNodes.join(", "));

			updateFoldersFromTree(data.tree);
		},
		dblclick: function(event, data) {
			data.node.toggleSelected();
		},
		keydown: function(event, data) {
			if( event.which === 32 ) {
				data.node.toggleSelected();
				return false;
			}
		},
/*	    filter: {
			mode: "dimm"
		},*/
		menu: {
			selector: "#myMenu",
			position: {my: "center"},
			create: function(event, data){
				//$.ui.fancytree.debug("Menu create ", data.$menu);
			},
			beforeOpen: function(event, data){
					data.$menu.context.innerHTML = data.$menu.context.innerHTML.replace(/#subfolder#/g, data.node.key);
					if (data.node.extraClasses != undefined && data.node.extraClasses.indexOf("excluded") > -1) {
						data.$menu.addClass("excluded");
					} else {
						data.$menu.removeClass("excluded");
					}
				//$.ui.fancytree.debug("Menu beforeOpen ", data.$menu, data.node);
			},
			open: function(event, data){
				//$.ui.fancytree.debug("Menu open ", data.$menu, data.node);
			},
			focus: function(event, data){
				//$.ui.fancytree.debug("Menu focus ", data.menuId, data.node);
			},
			select: function(event, data){
				switch(data.menuId) {
					case "#include":
						// remove item from exclude list
						excludedFolders = $("#excludedSubfolders").val().trim().split("\n");
						excludedFolders = excludedFolders.filter(function(i) { return i != data.node.key; });
						$("#excludedSubfolders").val(excludedFolders.join("\n"));
						removeExclusion(data.node.key);
					break;
					case "#exclude":
						excludedFolders = $("#excludedSubfolders").val().trim().split("\n");
						excludedFolders.push(data.node.key);
						$("#excludedSubfolders").val(excludedFolders.join("\n"));
					break;
				}
				settingChanged($("#excludedSubfolders")[0]);
				updateExcludedFolders();
				//alert("Menu select " + data.menuId + ", " + data.node);
			},
			close: function(event, data){
				//$.ui.fancytree.debug("Menu close ", data.$menu, data.node);
			}
		},

		// The following options are only required, if we have more than one tree on one page:
//				initId: "treeData",
		cookieId: "fancytree-Cb3",
		idPrefix: "fancytree-Cb3-"
	});
}

function initFancyTreeTransitions() {
	$("#transitionsFancyTree").fancytree({
		extensions: ["menu", "rps"/*"excludedSubfolders"/*, "filter"*/],
		checkbox: true,
		selectMode: 3,
		source: function() {
			if (typeof(window.external.jsGetSelectedEffects) !== "undefined") {
				return JSON.parse(window.external.jsGetSelectedEffects());
			} else {
				return $.getJSON("./js/effects.json");
			}
		},
		select: function(event, data) {
			if (typeof(window.external.jsSetSelectedEffects) !== "undefined") {
				return window.external.jsSetSelectedEffects(JSON.stringify(data.tree.toDict(true)));
			} else {
				alert(JSON.stringify(data.tree.toDict(true)));
			}
		},
		cookieId: "fancytree-Cb4",
		idPrefix: "fancytree-Cb4-"
	});
}

// The folders setting from the ticked folders in the tree
function updateFoldersFromTree(tree) {
	var selRootKeys = $.map(tree.getSelectedNodes(true), function(node) { return node.key; });
	// Saved folders the tree has no entry for (it couldn't show them) are kept, not dropped
	var folders = $.grep($("#folders").val().split("\n"), function(line) {
		line = line.trim();
		return line != "" && getFancytreeNodeFromFullPath(line) == null;
	});
	$.each(tree.getSelectedNodes(), function() {
		if (selRootKeys.indexOf(this.key) > -1) {
			// Tidy doubled backslashes, but keep the two that start a network path (\\server\share)
			var folder = getFullPathFromFancytreeNode(this);
			folders.push(folder.substring(0, 2) + folder.substring(2).replace(/\\\\+/g, "\\"));
			this.extraClasses = "root-node";
		} else {
			this.extraClasses = "not-root-node";
		}
		this.renderTitle();
	});
	$("#folders").val(folders.join("\n"));
	settingChanged($("#folders")[0]);
	updateExcludedFolders();
}

// Ticks a folder (C:\... or \\server\share\...) in the tree, adding it if the tree doesn't show it (#18)
function addFolderToTree(path) {
	var tree = $.ui.fancytree.getTree("#foldersFancyTree");
	if (!$("#tree").is(":visible")) {
		// Folder list (text) shown: add the line there; the tree is rebuilt from it on switching back
		var list = $("#folders").val().trim();
		$("#folders").val((list ? list + "\n" : "") + path);
		settingChanged($("#folders")[0]);
		return true;
	}
	var node = getFancytreeNodeFromFullPath(path, true);
	if (node == null) return false;
	if (path.substring(0, 2) == "\\\\") node.lazy = true; // its subfolders are listed when opened
	node.setSelected(true);
	node.makeVisible();
	updateFoldersFromTree(tree);
	return true;
}

var networkCheckId = 0;

function showNetworkFolderResult(text, kind) {
	$("#networkFolderResult").removeClass("ok warning checking").addClass(kind || "").text(text).show();
}

function addNetworkFolder(event) {
	if (event) event.preventDefault();
	var input = $("#networkFolderPath").val();
	if (input.trim() == "") return showNetworkFolderResult("Type the folder's network path first, for example \\\\nas\\photos.", "warning");
	if (typeof(window.external.jsCheckNetworkFolder) === "undefined") return alert("Can't check network folders in preview browser mode");
	var r = JSON.parse(window.external.jsCheckNetworkFolder(input, ++networkCheckId));
	if (r.error) return showNetworkFolderResult(r.error, "warning");
	$("#networkFolderPath").val(r.path);
	$("#addNetworkFolder").addClass("disabled");
	showNetworkFolderResult("Looking for " + r.path + "\u2026", "checking");
}

// Called from C# when the check of jsCheckNetworkFolder is done
function networkFolderChecked(json) {
	var r = JSON.parse(json);
	if (r.id != networkCheckId) return; // an older check
	$("#addNetworkFolder").removeClass("disabled");
	if (r.ok) {
		addFolderToTree(r.path);
		$("#networkFolderPath").val("");
		showNetworkFolderResult("Added " + r.path + ".", "ok");
	} else {
		showNetworkFolderResult(r.message, "warning");
		if (r.status == "Unreachable" || r.status == "AccessDenied") {
			// e.g. a NAS that is asleep now: it's fine to add it and let the screensaver try later
			$("<a href='#' class='addAnyway'>Add it anyway</a>").data("path", r.path).appendTo($("#networkFolderResult").append(" "));
		}
	}
}

function browseFolder(event) {
	event.preventDefault();
	if (typeof(window.external.jsFolderBrowserDialog) === "undefined") return alert("Can't browse for folders in preview browser mode");
	var start = $("#networkFolderPath").val().trim();
	var path = window.external.jsFolderBrowserDialog(start);
	if (path && path != start) {
		addFolderToTree(path);
		showNetworkFolderResult("Added " + path + ".", "ok");
	}
}

function getChildFromPathElements(pathElements, node, addNode) {
	if (addNode == undefined) addNode = false;
//		if (node.children == undefined || node.children == null)
//			return null;
	if (node.children != undefined) {
		if (pathElements[0].indexOf(":") > -1) pathElements[0] = pathElements[0] + "\\";
		for(var i = 0; i < node.children.length; i++) {
			if (pathElements[0] == node.children[i].key.toLowerCase()) {
				if (pathElements.length == 1) return node.children[i];
				pathElements.shift();
				return getChildFromPathElements(pathElements, node.children[i], addNode);
			}
		}
	}
	if (addNode) {
		node = node.addChildren([{
			title: pathElements[0],
			key: pathElements[0],
			folder: true
		},{
			title: "dummy",
			extraClasses: "hidden"
		}]);
		if (pathElements.length >= 1) pathElements.shift();
		if (pathElements.length == 0) return node;
		else return getChildFromPathElements(pathElements, node, addNode);
	}
}

function getFancytreeNodeFromFullPath(path, addNode) {
	if (addNode == undefined) addNode = false;
	path = path.toLowerCase();
	if (path.substring(0, 2) == "\\\\") {
		path = path.replace("\\\\", "network\\");
	} else {
		path = "computer\\" + path;
	}
	pathElements = path.replace(/\\\\/g, "\\").trim().split("\\");
	while(pathElements[pathElements.length-1] == "") pathElements.pop();
	return getChildFromPathElements(pathElements, $.ui.fancytree.getTree("#foldersFancyTree").rootNode, addNode);
}

function getFullPathFromFancytreeNode(node) {
		var folders = node.getParentList(false, true);
		var folder = "";
		$.each(folders, function() {
			if (this.getLevel() > 0) {
				folder += this.key;
				if (this.key[this.key.length-1] != '\\') folder += "\\";
			}
		});
		//alert(folders);
		var type = folder.split("\\", 1)[0].toLowerCase();
		switch(type) {
			case "computer":
				folder = folder.replace("computer\\", "");
			break;
			case "network":
				folder = folder.replace("network", "\\");
			break;
		}
		return folder;
}

function removeExclusion(folder) {
	$.each($.ui.fancytree.getTree("#foldersFancyTree").rootNode.findByKey(folder), function() {
		if (this.extraClasses != null) this.extraClasses = this.extraClasses.replace(/excluded/g, "");
		this.renderTitle();
	});
}

function updateExcludedFolders() {
	excludedFolders = $("#excludedSubfolders").val().trim().split("\n");

	// Clear old selection
	$.each($.ui.fancytree.getTree("#foldersFancyTree").rootNode.findAll(""), function() {
		if (this.extraClasses != undefined && this.extraClasses != null) this.extraClasses = this.extraClasses.replace(/excluded/g, "");
	});

	$.each(excludedFolders, function() {
		$.each($.ui.fancytree.getTree("#foldersFancyTree").rootNode.findByKey(this), function() {
			if (this.extraClasses == undefined) this.extraClasses = "excluded";
			else {
				if (this.extraClasses.indexOf("excluded") == -1) this.extraClasses += " excluded";
			}
			this.renderTitle();
		});
	});
}

/** Quick filters: years (multi-select dropdown) and months (checkboxes), on date taken else modified date **/
function quickFilterList(id) {
	return ($("#" + id).val() || "").split(",").map(function(s) { return s.trim(); }).filter(function(s) { return s != ""; });
}

// The filter used: quick filters and the custom filter lines, combined with AND
function combinedFilterSql(custom) {
	if (typeof(window.external.jsQuickFilterSql) !== "undefined") {
		return window.external.jsQuickFilterSql(
			$("#quickFilterYears").val() || "", $("#quickFilterYearsHide").prop("checked") ? "1" : "0",
			$("#quickFilterMonths").val() || "", $("#quickFilterMonthsHide").prop("checked") ? "1" : "0",
			custom || "",
			$("#quickFilterOnThisDay").prop("checked") ? $("#quickFilterDays").val().trim() || "2" : "");
	}
	return custom;
}

var yearCountsLoaded = false;
function loadYearCounts() {
	var years = [];
	if (typeof(window.external.jsGetYearCounts) !== "undefined") {
		try { years = JSON.parse(window.external.jsGetYearCounts()) || []; } catch (e) { years = []; }
	}
	var selected = quickFilterList("quickFilterYears");
	// Keep years selected earlier even if no photo has them now
	selected.forEach(function(y) {
		if (!years.some(function(o) { return o.year == y; })) years.push({ year: y, count: 0 });
	});
	years.sort(function(a, b) { return a.year < b.year ? 1 : (a.year > b.year ? -1 : 0); });
	var list = $("#yearPickerList").empty();
	years.forEach(function(o) {
		list.append($("<label/>")
			.append($('<input type="checkbox" class="yearOption"/>').val(o.year).prop("checked", selected.indexOf(o.year) >= 0))
			.append(document.createTextNode(" " + o.year + " "))
			.append($('<span class="count"/>').text("(" + Number(o.count).toLocaleString() + ")")));
	});
	if (years.length == 0) list.append($('<div class="empty"/>').text("No photos found yet"));
	yearCountsLoaded = true;
}

function updateQuickFilterDisplay() {
	var years = quickFilterList("quickFilterYears").sort().reverse();
	var text = years.length == 0 ? "All years" : ($("#quickFilterYearsHide").prop("checked") ? "All except " : "") + years.join(", ");
	$("#yearPickerButton .text").text(text);
	$("#yearPickerButton").attr("title", years.length == 0 ? "Select one or more years" : text);
	var months = quickFilterList("quickFilterMonths");
	$(".quickMonth").each(function() {
		$(this).prop("checked", months.indexOf($(this).val()) >= 0);
	});
	if (yearCountsLoaded) {
		$(".yearOption").each(function() {
			$(this).prop("checked", years.indexOf($(this).val()) >= 0);
		});
	}
}

// A quick filter changed: save it and apply the filter straight away
function quickFilterChanged() {
	updateQuickFilterDisplay();
	var any = quickFilterList("quickFilterYears").length + quickFilterList("quickFilterMonths").length > 0 || $("#quickFilterOnThisDay").prop("checked");
	if (any && !$("#useFilter").prop("checked")) {
		$("#useFilter").prop("checked", true);
		settingChanged($("#useFilter")[0]);
	}
	if ($("#useFilter").prop("checked")) applyFilter();
}

function setQuickFilterValue(id, values) {
	$("#" + id).val(values.join(","));
	settingChanged($("#" + id)[0]);
	quickFilterChanged();
}

function applyFilter() {
	filters.saveCurrentFilter(NaturalText.currentFilter);
	var key = filters.findKey(NaturalText.currentFilter);
	$("#filter").val(combinedFilterSql(filters.asSql(filters.filters[key])));
	settingChanged($("#filter")[0]);
	setTimeout(updatePhotosSummary, 0);
	if (typeof(window.external.jsApplyFilter) !== "undefined") {
		return window.external.jsApplyFilter($("#filter").val());
	} else {
		return alert("Can't apply '" + $("#filter").val() + "' filter in preview browser mode");
	}
}

function clearFilter() {
//	$("#useFilter").attr("checked", false);
	setTimeout(updatePhotosSummary, 0);
	if (typeof(window.external.jsClearFilter) !== "undefined") {
		return window.external.jsClearFilter("dummy");
	} else {
		return alert("Can't clear filter in preview browser mode");
	}
}

// Photos tab (#17): photos in the index, and how many the filters show
function updatePhotosSummary() {
	if (typeof(window.external.jsGetIndexSummary) === "undefined") return;
	var fromImmich = $("#photoSourceImmich").prop("checked");
	if (fromImmich) return $("#photosSummary").hide(); // the filters show the count from the server
	var use = $("#useFilter").prop("checked");
	var r;
	try {
		r = JSON.parse(window.external.jsGetIndexSummary(use ? $("#filter").val() : ""));
	} catch (e) {
		return;
	}
	if (r.error) return $("#photosSummary").hide();
	function n(x) { return Number(x).toLocaleString(); }
	var text;
	if (r.photos == 0) {
		text = "No photos in the index yet: they are added when the screensaver scans your folders.";
	} else {
		text = n(r.photos) + (r.photos == 1 ? " photo or video" : " photos and videos") + " in the index";
		if (!use) text += "; filters are off, so all of them are shown.";
		else if (r.shown != null) text += "; the filters show " + n(r.shown) + ".";
		else text += "; filters are on.";
	}
	$("#photosSummary").text(text).show();
}

function checkRawConverter() {
	var found = false;
	if (typeof(window.external.jsRawConverterAvailable) !== "undefined") {
		if (window.external.jsRawConverterAvailable($("#rawConverter").val()) == "true") {
			found = true;
		}
	}
	if (found) {
		$("#rawUseConverter").prop("disabled", false);
		$(".noRaw").hide();
		//settingChanged($("#rawConverter")[0]);
	} else {
		// prop, not attr: jQuery 3's attr(..., false) no longer changes the live state
		$("#rawUseConverter").prop("disabled", true);
		$("#rawUseConverter").prop("checked", false);
		$(".noRaw").show();
	}
}

/**
 * Called from RPS
 **/
// Formats WebView2 shows, and HEIC/HEIF (shown from a JPEG copy); keep in step with MediaFormats.cs
var supportedImageExtensions = [".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".webp", ".avif", ".svg", ".ico", ".heic", ".heif"];
var supportedVideoExtensions = [".mp4", ".m4v", ".mov", ".webm", ".ogv"];

// Warns about extensions in the image/video lists that can't be shown (files with them are skipped)
function checkMediaExtensions() {
	var unsupported = [];
	[["#imageExtensions", supportedImageExtensions], ["#videoExtensions", supportedVideoExtensions]].forEach(function(list) {
		($(list[0]).val() || "").toLowerCase().split(/[\s,;]+/).forEach(function(ext) {
			ext = ext.replace(/^\*/, "");
			if (ext == "" || ext == ".") return;
			if (ext.charAt(0) != ".") ext = "." + ext;
			if (list[1].indexOf(ext) < 0 && unsupported.indexOf(ext) < 0) unsupported.push(ext);
		});
	});
	if (unsupported.length > 0) {
		$("#unsupportedExtensions").text("Can't be shown, files are skipped: " + unsupported.join(" ")).show();
	} else {
		$("#unsupportedExtensions").hide();
	}
}

function persistantConfigLoaded() {
	checkRawConverter();
	checkMediaExtensions();
	$("#backgroundColour").spectrum("set", $("#backgroundColour").val());
	$("#wallpaperBackgroundColour").spectrum("set", $("#wallpaperBackgroundColour").val());
	$(".subOptions").each(function() {
		$(this).change();
	});
	initFilters();
	filters.setFilterListValue($("#wallpaperSourceFilterValue").val());
	updateQuickFilterDisplay();
	updateDeleteKeyOptions();
	updateMouseSensitivityOptions();
	if (typeof(immich) !== "undefined") immich.loaded();
	if (typeof(onScreenEditor) !== "undefined") onScreenEditor.loaded();
	setTimeout(updatePhotosSummary, 0);
}

// "Exit on mouse movement: Custom": the level only applies to Custom. Same formula as MouseExitDetector.DistanceForLevel
function mouseExitDistance(level) {
	level = Math.min(10, Math.max(1, Math.round(level)));
	return Math.round(20 * Math.pow(2, (level - 1) * 5 / 9));
}

function updateMouseSensitivityOptions() {
	var custom = $("#msCustom").prop("checked");
	$("#mouseSensitivityCustom").toggleClass("disabled", !custom);
	var level = parseInt($("#mouseSensitivityLevel").val(), 10);
	if (isNaN(level)) {
		$("#mouseSensitivityDistance").text("Enter a number from 1 to 10");
		return;
	}
	var px = mouseExitDistance(level);
	var mm = Math.round(px / 96 * 25.4);
	var text = "about " + mm + " mm (" + px + " pixels at 100% scaling) within half a second";
	if (level < 1 || level > 10) text = "1 to 10; " + Math.min(10, Math.max(1, level)) + " is used: " + text;
	$("#mouseSensitivityDistance").text(text);
}

// Delete key sub-options only apply with the delete key on; the zip name only with soft delete (subOptions)
function updateDeleteKeyOptions() {
	var on = $("#deleteKey").prop("checked");
	if (on) {
		$("#deleteKeyOptions").removeClass("disabled").find("input").prop("disabled", false);
		$("#deleteKeyOptions").change();
	} else {
		$("#deleteKeyOptions").addClass("disabled").find("input").prop("disabled", true);
	}
	checkRetireZipName();
}

// Same rules as Retirer.ZipNameOrDefault
function checkRetireZipName() {
	var name = ($("#retireZipName").val() || "").trim(), message = "";
	if (name == "" || /[\\\/:*?"<>|\x00-\x1f]/.test(name) || name.replace(/\./g, "") == "") {
		message = "Not a valid file name: _retired.zip will be used.";
	} else if (!/\.zip$/i.test(name)) {
		message = "'.zip' will be added: " + name + ".zip";
	}
	if (message) $("#retireZipNameWarning").text(message).show(); else $("#retireZipNameWarning").hide();
}

function settingChanged(object) {
	id = object.id;
	value = null;
	//beep();
	switch($(object).attr("type")) {
		case "checkbox":
			// Set to numeric value (international version translate True and False)
			if (object.checked) value = 1; else value = 0;
		break;
		case "radio":
			id = object.name;
			value = object.value;
		break;
		default:
			value = object.value;
		break;
	}
	if (typeof(window.external.jsInputChanged) !== "undefined") {
		window.external.jsInputChanged(id, value);
	}
}

jQuery.fn.highlightSlow = function () {
	$(this).each(function () {
		$(this).animate({ backgroundColor: "#ffff99" }, 500 )
					 .animate({ backgroundColor: "#ffff99" }, 2000 )
					 .animate({ backgroundColor: "white" }, 1500 )
	});
}

$(function(){
	// Rerun on refresh
	persistantConfigLoaded();

	/** Begin Tabs **/
	var tabs = $('#tabs > li');
	var content = $('#tabs-content > li');

	tabs.bind('click',function(){
		content.hide(); //hide all contents
		tabs.removeClass('current'); //remove 'current' classes
		$("#" + $(this).attr("data-tab")).show(); //show tab content that matches tab title index
		$(this).addClass('current'); //add current class on clicked tab title
	});

	// Opens a tab by name ("filters", "#tabMedia", ...). Folders and Filters are one tab, Photos (#17): the old
	// names still work and scroll to their section.
	function openTab(name) {
		var tab = name.replace("#tab", "").replace("#", "");
		tab = "tab" + tab.charAt(0).toUpperCase() + tab.substr(1).toLowerCase();
		var section = { tabFilters: "#filtersSection", tabPhotos: null, tabFolders: null };
		var target = tab in section ? "tabFolders" : tab;
		$("#tabs").find("[data-tab='" + target + "']").click();
		if (section[tab]) $(section[tab])[0].scrollIntoView();
	}
	// The program opens a tab too: K in the slideshow shows the Shortcut keys tab
	window.openTab = function(name) {
		openTab(name);
		window.scrollTo(0, 0);
		return $("#tabs li.current").data("tab");
	};

	if (window.location.hash.length > 0) {
		openTab(window.location.hash);
	} else {
		tabs.first().click();
	}

	// Select a tab and highlights a field
	$(".goToTab").click(function() {
		var highlight = $(this).data("highlight");
		openTab(this.href.slice(this.href.lastIndexOf('#')+1));
		if (highlight != null) {
			$(highlight).highlightSlow();
		}
	});

	// Photos tab: links to its sections
	$(".sectionLinks a").click(function(event) {
		event.preventDefault();
		var target = $(this.getAttribute("href"))[0];
		if (target) target.scrollIntoView();
	});

	//$("#tabs").find("[data-tab='tabFilters']").click();

	/** End Tabs **/

	/** Begin Advanced **/
	var showText = "Show advanced settings...";
	var hideText = "Hide advanced settings...";

	$(".advanced").after("<a href='#' class='toggleAdvanced'>" + showText + "</a>");

	$(".toggleAdvanced").click(function() {
		if ($(".advanced").is(":visible")) $(".toggleAdvanced").text(showText);
		else $(".toggleAdvanced").text(hideText);
		$(".advanced").toggle('slow');
		return false;
	});
	/** End Advanced **/

	$("#backgroundColour, #wallpaperBackgroundColour").spectrum({
			// spectrum-colorpicker2: "color" keeps the legacy look (swatch only); no alpha or empty value
			type: "color",
			showAlpha: false,
			allowEmpty: false,
			showInput: true,
			className: "full-spectrum",
			showInitial: true,
			showPalette: true,
			showSelectionPalette: true,
			clickoutFiresChange: true,
			maxPaletteSize: 10,
			preferredFormat: "hex",
			localStorageKey: "spectrum.demo",
			move: function (color) {

			},
			show: function () {

			},
			beforeShow: function () {

			},
			hide: function () {

			},
			change: function() {

			},
			palette: [
					["rgb(0, 0, 0)", "rgb(67, 67, 67)", "rgb(102, 102, 102)",
					"rgb(204, 204, 204)", "rgb(217, 217, 217)","rgb(255, 255, 255)"],
					["rgb(152, 0, 0)", "rgb(255, 0, 0)", "rgb(255, 153, 0)", "rgb(255, 255, 0)", "rgb(0, 255, 0)",
					"rgb(0, 255, 255)", "rgb(74, 134, 232)", "rgb(0, 0, 255)", "rgb(153, 0, 255)", "rgb(255, 0, 255)"],
					["rgb(230, 184, 175)", "rgb(244, 204, 204)", "rgb(252, 229, 205)", "rgb(255, 242, 204)", "rgb(217, 234, 211)",
					"rgb(208, 224, 227)", "rgb(201, 218, 248)", "rgb(207, 226, 243)", "rgb(217, 210, 233)", "rgb(234, 209, 220)",
					"rgb(221, 126, 107)", "rgb(234, 153, 153)", "rgb(249, 203, 156)", "rgb(255, 229, 153)", "rgb(182, 215, 168)",
					"rgb(162, 196, 201)", "rgb(164, 194, 244)", "rgb(159, 197, 232)", "rgb(180, 167, 214)", "rgb(213, 166, 189)",
					"rgb(204, 65, 37)", "rgb(224, 102, 102)", "rgb(246, 178, 107)", "rgb(255, 217, 102)", "rgb(147, 196, 125)",
					"rgb(118, 165, 175)", "rgb(109, 158, 235)", "rgb(111, 168, 220)", "rgb(142, 124, 195)", "rgb(194, 123, 160)",
					"rgb(166, 28, 0)", "rgb(204, 0, 0)", "rgb(230, 145, 56)", "rgb(241, 194, 50)", "rgb(106, 168, 79)",
					"rgb(69, 129, 142)", "rgb(60, 120, 216)", "rgb(61, 133, 198)", "rgb(103, 78, 167)", "rgb(166, 77, 121)",
					"rgb(91, 15, 0)", "rgb(102, 0, 0)", "rgb(120, 63, 4)", "rgb(127, 96, 0)", "rgb(39, 78, 19)",
					"rgb(12, 52, 61)", "rgb(28, 69, 135)", "rgb(7, 55, 99)", "rgb(32, 18, 77)", "rgb(76, 17, 48)"]
			]
	});

	$( ".linkButton" ).button();

	$( ".button" )
		.button()
		.click(function( event ) {
			event.preventDefault();
	});

	/**
	 * Disable sub options for radio groups
	 **/
	$(".subOptions").change(function() {
		$("input[type=radio]", this).each(function() {
			var disabled = false;
			if ($("input:radio[name=" + $(this).attr("name") + "]:checked").attr("id") != undefined) disabled = (this.id != $("input:radio[name=" + $(this).attr("name") + "]:checked").attr("id").toString());
			$("." + this.id + " input, ." + this.id + " select, ." + this.id + " textarea").each(function() { $(this).prop("disabled", disabled); });
			$("." + this.id).each(function() {
				$(this).toggleClass("disabled", disabled);
		});
		});
	});

	$(".subOptions").change();

	$(".browseFile .button").click(function() {
		var id = this.id.replace("Browse", "");
		if (typeof(window.external.jsFileBrowserDialog) === "undefined") {
			alert("Can't display folder browse dialog in browser preview mode");
		} else {
			$("#" + id).val(window.external.jsFileBrowserDialog($("#" + id).val(), $("#" + id).attr("data-filter")));
			$("#" + id).change();
		}
	});

	$("#debugLogLocation").click(function() {
		try {
			window.external.jsOpenProgramAppDataFolder();
		} catch(e) {
		}
	});

	$("#add_filter_dimension").click(function() {
		filters.editorAddLine();
	});

	$("#saveFilter").click(function() {
		filters.saveCurrentFilter($("#filterName").val());
		settingChanged($("#filterName")[0]);
	});

	$("#save").click(function() {
		try {
			if (window.external.savePersistantConfig()) {
				alert("Settings saved");
			} else {
				alert("An error occured whilst trying to save settings.");
			}

			//beep();
		} catch(e) {
			alert("Can't automatically save settings in browser preview mode");
		}
	});

	$("#detectUFRaw").click(function() {
		if (typeof(window.external.jsGetUFRawLocation) === "undefined") {
			alert("Can't automatically get UFRaw location in browser preview mode");
		} else {
			path = window.external.jsGetUFRawLocation();
			if (path.length > 0) {
				$("#rawConverter").val(path);
				settingChanged($("#rawConverter")[0]);
			} else {
				alert("UFRaw location not automatically detected. Set location of 'ufraw-batch.exe' manually?");
			}
			checkRawConverter();
		}
	});

	$("#imageExtensions, #videoExtensions").on('change keyup', checkMediaExtensions);

	$("#rawConverter").on('change keyup' ,function(){
		checkRawConverter();
		settingChanged($("#rawConverter")[0]);
	});

	$(".hideMessage").click(function() {
		$("#donation").hide();
	});

	$("#useFilter").change(function() {
		if ($(this).prop("checked")) {
			applyFilter();
		} else {
			clearFilter();
		}
	});

	$("#deleteKey").change(updateDeleteKeyOptions);
	$("input[name=mouseSensitivity]").change(updateMouseSensitivityOptions);
	$("#mouseSensitivityLevel").on("change keyup", updateMouseSensitivityOptions);
	$("#retireZipName").on("change keyup", checkRetireZipName);

	// Quick filters
	$("#yearPickerButton").click(function(e) {
		e.preventDefault();
		if (!yearCountsLoaded) loadYearCounts();
		$("#yearPicker").toggleClass("open");
	});
	$(document).on("mousedown", function(e) {
		if (!$(e.target).closest("#yearPicker").length) $("#yearPicker").removeClass("open");
	});
	$("#yearPickerList").on("change", ".yearOption", function() {
		var years = [];
		$(".yearOption:checked").each(function() { years.push($(this).val()); });
		setQuickFilterValue("quickFilterYears", years);
	});
	$("#yearPickerClear").click(function(e) {
		e.preventDefault();
		$(".yearOption").prop("checked", false);
		setQuickFilterValue("quickFilterYears", []);
	});
	$(".quickMonth").change(function() {
		var months = [];
		$(".quickMonth:checked").each(function() { months.push($(this).val()); });
		setQuickFilterValue("quickFilterMonths", months);
	});
	$("#quickFilterYearsHide, #quickFilterMonthsHide, #quickFilterOnThisDay, #quickFilterDays").change(function() {
		quickFilterChanged();
	});

	$("#clearWallpaper").click(function() {
		if (typeof(window.external.resetWallpaper) !== "undefined") {
			window.external.resetWallpaper();
		}
		alert("Wallpaper reset");
	});

	$("#applyFilter").click(function() {
		$("#useFilter").prop("checked", true);
		applyFilter();
	});

	$("#clearFilter").click(function() {
		$("#useFilter").prop("checked", false);
		clearFilter();
	});

	// Media > Advanced settings > Reset photo index (#16)
	$("#resetIndex").click(function(e) {
		e.preventDefault();
		if (typeof(window.external.jsResetIndex) === "undefined") {
			return alert("Can't reset the photo index in preview browser mode");
		}
		if (!confirm("Reset the photo index?\n\nThe list of photos and the metadata read from them are emptied, and your folders are scanned again. Settings, filters and slide history are kept.\n\nReading the metadata again can take hours for a large library.")) return;
		$("#resetIndexResult").text(window.external.jsResetIndex("dummy")).show();
		updatePhotosSummary();
	});

	$(".expandSelected").click(function() {
		if (!$("#tree").is(":visible")) {
			$(".toggleTreeTextareas").click();
		}
		$.each($.ui.fancytree.getTree("#foldersFancyTree").getSelectedNodes(true), function(node){
			this.makeVisible(true);
		});
	});

	// Network folders (#18)
	$("#addNetworkFolder").click(addNetworkFolder);
	$("#networkFolderPath").keydown(function(event) {
		if (event.which === 13) addNetworkFolder(event);
	});
	$("#browseFolder").click(browseFolder);
	$("#networkFolderResult").on("click", ".addAnyway", function(event) {
		event.preventDefault();
		var path = $(this).data("path");
		addFolderToTree(path);
		$("#networkFolderPath").val("");
		showNetworkFolderResult("Added " + path + ". The screensaver shows its photos once it can reach it.", "ok");
	});

	$(".toggleTreeTextareas").click(function() {
		$("#textareas textarea").height($("#foldersFancyTree").height());
		if ($("#tree").is(":visible")) {
			var folders = "";
			$.each($.ui.fancytree.getTree("#foldersFancyTree").getSelectedNodes(true), function(node){
				folders += getFullPathFromFancytreeNode(this) + "\n";
			});
			$('#folders').val(folders.trim());
		} else {
			// Call $('#folders') before $.each as IE looses value after call!?!
			folders = $('#folders').val().trim().split("\n");

			$.each($.ui.fancytree.getTree("#foldersFancyTree").getSelectedNodes(true), function(node){
				this.setSelected(false);
			});

			for(var i = 0; i < folders.length; i++) {
				node = getFancytreeNodeFromFullPath(folders[i], true);
				if (node != null) {
					node.setSelected(true);
				}
			}
			removeExclusion("");
			updateExcludedFolders();
		}

		$("#tree").toggle();
		$("#textareas").toggle();
		var text = $(".toggleTreeTextareas span").text();
		$(".toggleTreeTextareas span").text($(".toggleTreeTextareas").attr("data-toggle"));
		$(".toggleTreeTextareas").attr("data-toggle", text);
		//alert( "Handler for .click() called." );
	});

	if (typeof(window.external.getInitialFoldersJSON) === "undefined") {
		// Manually initiale on in browser preview
		initFancyTreeFolder();
		initFancyTreeTransitions();
		updateExcludedFolders();
	}

	$("#backgroundColour").change(function() {
		if (typeof(window.external.InvokeScriptOnMonitor) !== "undefined") {
			window.external.InvokeScriptOnMonitor(-1, "setBackgroundColour", $("#backgroundColour").val());
		}
	});

	$("#wallpaperSourceFilterDropdown").change(function() {
		$("#wallpaperSourceFilterValue").val(this.value);
		var key = filters.findKey(this.value);
		if (key != undefined) {
				$("#wallpaperSourceFilterSQL").val(filters.asSql(filters.filters[key]));
				//alert($("#wallpaperSourceFilterSQL").val());
		}

		settingChanged($("#wallpaperSourceFilterValue")[0]);
		settingChanged($("#wallpaperSourceFilterSQL")[0]);
	});



	$(".pathParts input").change(function() {
		if (typeof(window.external.InvokeScriptOnMonitor) !== "undefined") {
			var params = [ "." + $(this).data("value"), this.checked ];
			window.external.InvokeScriptOnMonitor(-1, "toggle", params.join(";"));
		}
	});

	$(".external, .external a").click(function(event) {
		if (typeof(window.external.jsOpenExternalLink) !== "undefined") {
			window.external.jsOpenExternalLink($(this).attr("href"));
			event.preventDefault();
		}
	});
});

function searchSettings(event) {
	var sets = document.querySelectorAll(".set");
	if (sets != undefined) {
		for(var i = 0; i < sets.length; i++) {
			if (sets[i].textContent.toLowerCase().includes(this.value.toLowerCase())) {
				sets[i].style.display = 'block';
			} else {
				sets[i].style.display = 'none';
			}
		}
		//$(sets).removeHighlight();
		//$(sets).highlight(this.value.toLowerCase());
	}
}

// Adds the Monitor 2+ sections and connects the page's inputs to the settings (settingChanged). Runs once per
// page load, whichever of loadPersistantConfig and applyPersistantToPage calls it first.
var monitorsInitialised = false;
function initMonitors(count) {
	if (monitorsInitialised) return;
	monitorsInitialised = true;
	if (count > 1) {
		// Each block for monitor 1 is repeated: on the Monitors tab and on the On screen tab
		["#M1", "#onScreenM1"].forEach(function(block) {
			var h = $(block)[0].outerHTML;
			for(i = count; i > 1; i--) {
				$(h.replace(/M1/g, "M" + i).replace("Monitor 1", "Monitor " + i)).insertAfter(block);
			}
		});
	}
	$(".multimonitor input, .multimonitor textarea").bind('change keyup input', function() {
		if (typeof(window.external.InvokeScriptOnMonitor)=== "undefined") {
			alert("Not support on browser preview");
			return;
		}

		var monitor = this.id.match(/(.*)M([0-9]+)$/);
		var action = monitor[1];
		var monitor = monitor[2] - 1;

		switch(action) {
			case "showQuickMetadata":
				var params = [ "#quickMetadata", this.checked ];
				if (typeof(window.external.InvokeScriptOnMonitor) !== "undefined") {
					window.external.InvokeScriptOnMonitor(monitor, "toggle", params.join(";"));
				}
			break;
			case "showFilename":
				var params = [ "#filename", this.checked ];
				if (typeof(window.external.InvokeScriptOnMonitor) !== "undefined") {
					window.external.InvokeScriptOnMonitor(monitor, "toggle", params.join(";"));
				}
			break;
			case "showIndexProgress":
				var params = [ "#indexprogress", this.checked ];
				if (typeof(window.external.InvokeScriptOnMonitor) !== "undefined") {
					window.external.InvokeScriptOnMonitor(monitor, "toggle", params.join(";"));
				}
			break;

			case "noClock":
			case "currentClock":
			case "elapsedClock":
				var params = [ action.replace("Clock", "") ];
				if (typeof(window.external.InvokeScriptOnMonitor) !== "undefined") {
					window.external.InvokeScriptOnMonitor(monitor, "setClockType", params.join(";"));
				}
			break;
			case "clockFormat":
				if (typeof(window.external.InvokeScriptOnMonitor) !== "undefined") {
					window.external.InvokeScriptOnMonitor(monitor, "setClockFormat", $(this).val());
				}
			break;
/*
	$(".clockFormat").bind('change keyup input', function() {
		if (typeof(window.external.InvokeScriptOnMonitor) !== "undefined") {
			window.external.InvokeScriptOnMonitor(-1, "setClockFormat", $(this).val());
		}
	});*/

		}
	});

	// Assign change / keyups after monitors are initialised.
	// Quick filter checkboxes are saved through their hidden input (quickFilterYears/quickFilterMonths)
	// Filter editor lines are saved in the filters setting, not one setting per box
	// .noSetting: controls that aren't settings of their own (Immich connection and filter)
	$("input,textarea,select").not(".quickMonth, .yearOption, #filterLines :input, #networkFolderPath, .noSetting").change(function() {
		settingChanged(this);
	});

	// ToDo: Test whether this slows down text entry?
	$("input[type=text],textarea").not("#filterLines :input, #networkFolderPath, .noSetting").keyup(function() {
		settingChanged(this);
	});

	$( "input[type=number]" ).spinner({
			min: 1,
			spin: function( event, ui ) { settingChanged(this); },
			change: function( event, ui ) { settingChanged(this); },
  });

	$( "#rememberLast" ).spinner({
			min: 0
	});

	$( "#mouseSensitivityLevel" ).spinner({
			min: 1,
			max: 10,
			spin: function( event, ui ) { var e = this; setTimeout(function() { settingChanged(e); updateMouseSensitivityOptions(); }, 0); },
	});
}

window.onload = function() {
	document.getElementById("search").onkeyup = searchSettings;
	// In the program the filters load with the settings (persistantConfigLoaded); in a plain browser use the sample
	if (typeof(window.external.jsGetFilters) === "undefined") initFilters();
	// Init preview with ?m=# monitors
	if (typeof(window.external.InvokeScriptOnMonitor)=== "undefined") {
		var params = getQueryStrings();
		if (typeof params["m"] == "undefined") params["m"] = 3;
		initMonitors(params["m"]);
		if (params["m"] > 1) {
			$("body").addClass("multi");
		}
	}
}

