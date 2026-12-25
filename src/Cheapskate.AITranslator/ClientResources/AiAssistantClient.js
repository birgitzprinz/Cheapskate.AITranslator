define([
    "require",
    "dojo/i18n!cheapskate/nls/AiAssistant",
    "cheapskate/TranslationTones",
    "xstyle/css!cheapskate/AiAssistant.css"
], function (require, strings, translationTones) {
    "use strict";

    var endpoint = "/api/cheapskate/ai-translator/assistant";
    var availabilityCache = Object.create(null);
    var availabilityRequests = Object.create(null);
    var actions = [
        ["Ask", strings.ask],
        ["Translate", strings.translate],
        ["Summarize", strings.summarize],
        ["Elaborate", strings.elaborate],
        ["Shorten", strings.shorten],
        ["Refine", strings.refine],
        ["CheckSpellingAndGrammar", strings.checkSpellingAndGrammar],
        ["ChangeTone", strings.changeTone]
    ];
    var actionIcons = {
        Ask: ["M4 5h16v11H11l-5 4v-4H4z", "M9 9a2 2 0 1 1 3.5 1.3c-.9.7-1.5 1-1.5 2.2", "M11 15h.01"],
        Translate: ["M3 5h10M8 3v2m3 0c-.6 4.2-3.1 7.3-7 9", "M5 8c1.6 2.4 3.6 4 6 5", "m14 20 4-10 4 10m-6.5-3h5"],
        Summarize: ["M5 6h14M5 10h14M5 14h9M5 18h6"],
        Elaborate: ["m12 3 1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8z", "m19 15 .9 2.1L22 18l-2.1.9L19 21l-.9-2.1L16 18l2.1-.9z"],
        Shorten: ["M4 8h6m0 0L7 5m3 3L7 11", "M20 16h-6m0 0 3-3m-3 3 3 3", "M10 12h4"],
        Refine: ["m4 20 4.5-1 10-10a2.1 2.1 0 0 0-3-3l-10 10z", "m13.5 7.5 3 3", "M4 4h5M4 8h3"],
        CheckSpellingAndGrammar: ["M12 3 3 20h18z", "M12 9v4", "M12 16h.01", "m16 6 2 2 4-4"],
        ChangeTone: ["M12 3a9 9 0 1 0 9 9h-4a2 2 0 0 1-2-2c0-1.1.9-2 2-2h3A9 9 0 0 0 12 3z", "M7.5 10h.01M10 6.5h.01M15 6.5h.01"],
        Tone: ["M12 3a9 9 0 1 0 9 9h-4a2 2 0 0 1-2-2c0-1.1.9-2 2-2h3A9 9 0 0 0 12 3z", "M7.5 10h.01M10 6.5h.01M15 6.5h.01"]
    };

    function getAvailability(contentLink, forceRefresh) {
        var key = contentLink || "";
        var cached = availabilityCache[key];
        if (!forceRefresh && cached && cached.expiresAt > Date.now()) {
            return Promise.resolve(cached.value);
        }
        if (!forceRefresh && availabilityRequests[key]) {
            return availabilityRequests[key];
        }

        var url = endpoint + "/availability";
        if (key) {
            url += "?contentLink=" + encodeURIComponent(key);
        }
        var request = fetch(url, {
            credentials: "same-origin",
            cache: "no-store",
            headers: { "Accept": "application/json" }
        }).then(function (response) {
            if (!response.ok) {
                throw new Error("availability");
            }
            return response.json();
        }).then(function (availability) {
            if (!availability || typeof availability.enabled !== "boolean") {
                throw new Error("invalid-availability");
            }
            if (availability.enabled) {
                availabilityCache[key] = {
                    value: availability,
                    expiresAt: Date.now() + 10000
                };
            } else {
                delete availabilityCache[key];
            }
            return availability;
        });
        availabilityRequests[key] = request;
        request.then(function () {
            if (availabilityRequests[key] === request) {
                delete availabilityRequests[key];
            }
        }, function () {
            if (availabilityRequests[key] === request) {
                delete availabilityRequests[key];
            }
        });
        return request;
    }

    function getContentLink(context) {
        if (!context) {
            return "";
        }
        var link = context.contentLink || context.ContentLink || context.contentLinkString || context.contentId;
        if (link && typeof link === "object") {
            if (typeof link.id === "string" && link.id.indexOf("_") >= 0) {
                return link.id;
            }
            var id = link.id || link.ID || link.contentId;
            var workId = link.workId || link.WorkID;
            if (id != null) {
                return String(id) + (workId != null ? "_" + String(workId) : "");
            }
        }
        return link == null ? "" : String(link);
    }

    function resolveContentLink(value) {
        return Promise.resolve(value).then(function (context) {
            var link = typeof context === "string" ? context : getContentLink(context);
            if (link) {
                return link;
            }

            var currentContentLink = window.cheapskateAiAssistantContentLink;
            link = typeof currentContentLink === "string"
                ? currentContentLink
                : getContentLink(currentContentLink);
            if (link) {
                return link;
            }

            return Promise.resolve(window.cheapskateAiAssistantContentLinkPromise).then(function (currentContext) {
                return typeof currentContext === "string"
                    ? currentContext
                    : getContentLink(currentContext);
            });
        });
    }

    function createMenu(anchor, adapter, contentLink) {
        closeMenu();
        var menu = document.createElement("div");
        menu.className = "cheapskate-ai-assistant-menu";
        menu.setAttribute("role", "menu");
        menu.setAttribute("aria-label", strings.menuLabel);
        document.body.appendChild(menu);
        activeMenu = menu;
        activeMenuAnchor = anchor;
        registerMenuDismissal(anchor, adapter);

        var rect = anchor.getBoundingClientRect();
        menu.style.left = Math.max(8, Math.min(rect.right - 220, window.innerWidth - 228)) + "px";
        menu.style.top = Math.min(rect.bottom + 4, window.innerHeight - 320) + "px";

        actions.forEach(function (item) {
            var button = document.createElement("button");
            button.type = "button";
            button.setAttribute("role", "menuitem");
            appendIcon(button, item[0]);
            var label = document.createElement("span");
            label.className = "cheapskate-ai-assistant-menu-label";
            label.textContent = item[0] === "Translate" ? strings.translateToLoading : item[1];
            button.appendChild(label);
            if (item[0] === "Translate") {
                updateTranslateLabel(label, contentLink, menu);
            }
            button.addEventListener("click", function () {
                if (item[0] === "ChangeTone") {
                    createToneMenu(menu, button, adapter, contentLink);
                    return;
                }
                closeMenu();
                startAction(item[0], "", adapter, contentLink);
            });
            menu.appendChild(button);
        });
        menu.querySelector("button").focus();
    }

    function registerMenuDismissal(anchor, adapter) {
        activeMenuDocuments = [document];
        if (adapter && typeof adapter.getOutsideClickDocuments === "function") {
            var additionalDocuments = adapter.getOutsideClickDocuments() || [];
            additionalDocuments.forEach(function (outsideDocument) {
                if (outsideDocument && activeMenuDocuments.indexOf(outsideDocument) < 0) {
                    activeMenuDocuments.push(outsideDocument);
                }
            });
        }

        activeMenuOutsideClickHandler = function (event) {
            if (!activeMenu
                || activeMenu.contains(event.target)
                || (activeMenuAnchor && activeMenuAnchor.contains(event.target))) {
                return;
            }
            closeMenu();
        };
        activeMenuEscapeHandler = function (event) {
            if (event.key === "Escape") {
                closeMenu();
            }
        };
        activeMenuDocuments.forEach(function (outsideDocument) {
            outsideDocument.addEventListener("pointerdown", activeMenuOutsideClickHandler, true);
            outsideDocument.addEventListener("keydown", activeMenuEscapeHandler, true);
        });
    }

    function appendIcon(container, iconName) {
        var svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
        svg.setAttribute("viewBox", "0 0 24 24");
        svg.setAttribute("class", "cheapskate-ai-assistant-menu-icon");
        svg.setAttribute("aria-hidden", "true");
        svg.setAttribute("focusable", "false");
        actionIcons[iconName].forEach(function (pathData) {
            var path = document.createElementNS("http://www.w3.org/2000/svg", "path");
            path.setAttribute("d", pathData);
            svg.appendChild(path);
        });
        container.appendChild(svg);
    }

    function updateTranslateLabel(label, contentLink, menu) {
        getAvailability(contentLink).then(function (availability) {
            if (menu.isConnected && availability.language) {
                label.textContent = strings.translateTo.replace("{language}", availability.language);
            } else if (menu.isConnected) {
                label.textContent = strings.translate;
            }
        }).catch(function () {
            if (menu.isConnected) {
                label.textContent = strings.translate;
            }
        });
    }

    var activeMenu;
    var activeMenuAnchor;
    var activeMenuDocuments = [];
    var activeMenuOutsideClickHandler;
    var activeMenuEscapeHandler;

    function closeMenu() {
        activeMenuDocuments.forEach(function (outsideDocument) {
            if (activeMenuOutsideClickHandler) {
                outsideDocument.removeEventListener("pointerdown", activeMenuOutsideClickHandler, true);
            }
            if (activeMenuEscapeHandler) {
                outsideDocument.removeEventListener("keydown", activeMenuEscapeHandler, true);
            }
        });
        activeMenuDocuments = [];
        activeMenuOutsideClickHandler = null;
        activeMenuEscapeHandler = null;
        activeMenuAnchor = null;
        if (activeMenu) {
            activeMenu.remove();
            activeMenu = null;
        }
        document.querySelectorAll(".cheapskate-ai-assistant-menu").forEach(function (menu) {
            menu.remove();
        });
    }

    function createToneMenu(parentMenu, trigger, adapter, contentLink) {
        var existingSubmenu = parentMenu.querySelector(".cheapskate-ai-assistant-submenu");
        if (existingSubmenu) {
            existingSubmenu.remove();
            trigger.setAttribute("aria-expanded", "false");
            return;
        }

        var menu = document.createElement("div");
        menu.className = "cheapskate-ai-assistant-menu cheapskate-ai-assistant-submenu";
        menu.setAttribute("role", "menu");
        menu.setAttribute("aria-label", strings.changeTone);
        trigger.setAttribute("aria-expanded", "true");
        parentMenu.appendChild(menu);
        var rect = trigger.getBoundingClientRect();
        var left = rect.right + 4;
        if (left + 228 > window.innerWidth) {
            left = Math.max(8, rect.left - 224);
        }
        menu.style.left = left + "px";
        menu.style.top = Math.max(8, Math.min(rect.top, window.innerHeight - 300)) + "px";

        translationTones.forEach(function (tone) {
            var button = document.createElement("button");
            button.type = "button";
            button.setAttribute("role", "menuitem");
            appendIcon(button, "Tone");
            var label = document.createElement("span");
            label.className = "cheapskate-ai-assistant-menu-label";
            label.textContent = tone[1];
            button.appendChild(label);
            button.addEventListener("click", function () {
                closeMenu();
                startAction("ChangeTone", tone[0], adapter, contentLink);
            });
            menu.appendChild(button);
        });
        menu.querySelector("button").focus();
    }

    function startAction(action, tone, adapter, contentLink) {
        var source = adapter.getValue();
        if (!source && action !== "Ask") {
            window.alert(strings.emptySource);
            return;
        }
        var dialog = document.createElement("dialog");
        dialog.className = "cheapskate-ai-assistant-dialog";
        dialog.setAttribute("aria-labelledby", "cheapskate-ai-assistant-title");
        dialog.innerHTML =
            '<h2 id="cheapskate-ai-assistant-title"></h2>' +
            '<label data-prompt-label></label><textarea data-prompt></textarea>' +
            '<p data-assistant-status role="status" aria-live="polite"></p>' +
            '<div class="cheapskate-ai-assistant-loading-overlay" data-assistant-loading hidden role="status" aria-live="polite">' +
            '<span class="cheapskate-ai-assistant-spinner" aria-hidden="true"></span><span data-loading-label></span></div>' +
            '<p data-assistant-error role="alert" hidden></p>' +
            '<h3 data-result-label hidden></h3><div data-result hidden role="region"></div>' +
            '<div data-assistant-actions><button type="button" data-cancel></button>' +
            '<button type="button" data-send></button><button type="button" data-use hidden></button></div>';
        document.body.appendChild(dialog);

        var title = dialog.querySelector("h2");
        var promptLabel = dialog.querySelector("[data-prompt-label]");
        var prompt = dialog.querySelector("[data-prompt]");
        var status = dialog.querySelector("[data-assistant-status]");
        var loadingOverlay = dialog.querySelector("[data-assistant-loading]");
        var loadingLabel = dialog.querySelector("[data-loading-label]");
        var error = dialog.querySelector("[data-assistant-error]");
        var resultLabel = dialog.querySelector("[data-result-label]");
        var result = dialog.querySelector("[data-result]");
        if (adapter.format !== "RichText") {
            result.classList.add("cheapskate-ai-assistant-plain-result");
        }
        var cancel = dialog.querySelector("[data-cancel]");
        var send = dialog.querySelector("[data-send]");
        var use = dialog.querySelector("[data-use]");
        var asking = action === "Ask";
        var snapshot = source;
        var resultValue = "";
        var requestController;
        title.textContent = strings.dialogTitle;
        promptLabel.textContent = strings.promptLabel;
        resultLabel.textContent = strings.resultLabel;
        cancel.textContent = strings.cancel;
        send.textContent = strings.send;
        use.textContent = strings.useResult;
        loadingLabel.textContent = strings.loading;
        prompt.hidden = !asking;
        promptLabel.hidden = !asking;
        send.hidden = !asking;

        cancel.addEventListener("click", function () {
            if (requestController) {
                requestController.abort();
            }
            dialog.close();
        });

        dialog.addEventListener("cancel", function () {
            if (requestController) {
                requestController.abort();
            }
        });

        send.addEventListener("click", function () {
            var enteredPrompt = prompt.value.trim();
            if (!enteredPrompt) {
                error.textContent = strings.promptRequired;
                error.hidden = false;
                prompt.focus();
                return;
            }
            snapshot = adapter.getValue();
            generate(enteredPrompt);
        });

        var onChangeAfterClose = false;
        use.addEventListener("click", function () {
            if (adapter.getValue() !== snapshot
                && !window.confirm(strings.staleValue)) {
                return;
            }
            onChangeAfterClose = true;
            dialog.close();
        });

        dialog.addEventListener("close", function () {
            if (requestController) {
                requestController.abort();
            }
            dialog.remove();
            if (onChangeAfterClose) {
                if (typeof adapter.focus === "function") {
                    adapter.focus();
                }
                adapter.setValue(resultValue);
                if (typeof adapter.onChange === "function") {
                    adapter.onChange(resultValue);
                }
            }
        });

        dialog.showModal();
        if (asking) {
            prompt.focus();
        } else {
            generate("");
        }

        async function generate(enteredPrompt) {
            send.disabled = true;
            status.textContent = strings.loading;
            loadingOverlay.hidden = false;
            error.hidden = true;
            use.hidden = true;
            requestController = new AbortController();
            try {
                var availability = await getAvailability(contentLink, true);
                if (!availability.enabled) {
                    error.textContent = strings.unavailableError;
                    error.hidden = false;
                    status.textContent = "";
                    return;
                }
                var headers = {
                    "Content-Type": "application/json",
                    "Accept": "application/json"
                };
                if (availability.requestHeaderName) {
                    headers[availability.requestHeaderName] = availability.requestToken;
                }
                var richTextRequest = adapter.format === "RichText"
                    ? prepareRichTextRequest(snapshot)
                    : null;
                var response = await fetch(endpoint, {
                    method: "POST",
                    credentials: "same-origin",
                    signal: requestController.signal,
                    headers: headers,
                    body: JSON.stringify({
                        action: action,
                        prompt: asking ? enteredPrompt : null,
                        sourceText: richTextRequest ? richTextRequest.sourceText : snapshot,
                        format: adapter.format,
                        tone: action === "ChangeTone" ? tone : "Neutral",
                        contentLink: contentLink
                    })
                });
                var payload = await response.json().catch(function () { return {}; });
                if (!response.ok) {
                    error.textContent = response.status === 429 || payload.code === "provider_quota"
                        ? strings.quotaError
                        : response.status === 403 || payload.code === "assistant_unavailable"
                            ? strings.unavailableError
                            : strings.genericError;
                    error.hidden = false;
                    status.textContent = "";
                    return;
                }
                if (typeof payload.result !== "string") {
                    throw new Error("invalid-result");
                }
                resultValue = adapter.format === "RichText"
                    ? sanitizeRichText(payload.result, richTextRequest)
                    : payload.result;
                if (adapter.format === "RichText") {
                    result.innerHTML = resultValue;
                } else {
                    result.textContent = resultValue;
                }
                prompt.hidden = true;
                promptLabel.hidden = true;
                send.hidden = true;
                resultLabel.hidden = false;
                result.hidden = false;
                use.hidden = false;
                status.textContent = "";
                use.focus();
            } catch (requestError) {
                if (requestError.name !== "AbortError") {
                    error.textContent = requestError.code === "rich-text-structure"
                        ? strings.richTextStructureError
                        : requestError instanceof TypeError
                            ? strings.networkError
                            : strings.genericError;
                    error.hidden = false;
                    status.textContent = "";
                }
            } finally {
                loadingOverlay.hidden = true;
                send.disabled = false;
            }
        }
    }

    function attachButton(button, adapter, getLink) {
        button.className = "cheapskate-ai-assistant-control";
        button.type = "button";
        var icon = document.createElement("img");
        icon.src = require.toUrl("cheapskate/writing-assistant-icon.png");
        icon.alt = "";
        icon.draggable = false;
        icon.className = "cheapskate-ai-assistant-control-icon";
        button.appendChild(icon);
        button.setAttribute("aria-label", strings.buttonLabel);
        button.title = strings.buttonLabel;
        button.addEventListener("click", function () {
            if (activeMenu && activeMenuAnchor === button) {
                closeMenu();
                return;
            }
            var link;
            try {
                link = typeof getLink === "function" ? getLink() : getLink;
            } catch (error) {
                console.error("Cheapskate Writing Assistant could not resolve the current content.", error);
                window.alert(strings.unavailableError);
                return;
            }
            resolveContentLink(link).then(function (resolvedContentLink) {
                if (!resolvedContentLink) {
                    window.alert(strings.unavailableError);
                    return;
                }
                createMenu(button, adapter, resolvedContentLink);
            }, function (error) {
                console.error("Cheapskate Writing Assistant could not resolve the current content.", error);
                window.alert(strings.unavailableError);
            });
        });
    }

    function createTinyMceAdapter(editor) {
        return {
            format: "RichText",
            getOutsideClickDocuments: function () {
                var editorDocument = editor.getDoc();
                return editorDocument ? [editorDocument] : [];
            },
            getValue: function () { return editor.getContent(); },
            setValue: function (value) {
                editor.undoManager.transact(function () {
                    editor.setContent(value);
                });
                editor.fire("input");
                editor.fire("change");
                editor.focus();
            }
        };
    }

    function prepareRichTextRequest(html) {
        var parsed = new DOMParser().parseFromString(html, "text/html");
        var prefix = "__CHEAPSKATE_AI_" + Date.now().toString(36) + "_" +
            Math.random().toString(36).slice(2) + "_";
        while (html.indexOf(prefix) !== -1) {
            prefix += "_";
        }

        var elements = Array.prototype.slice.call(parsed.body.querySelectorAll("*")).map(function (element) {
            return {
                tagName: element.tagName.toLowerCase(),
                attributes: Array.prototype.slice.call(element.attributes).map(function (attribute) {
                    return { name: attribute.name, value: attribute.value };
                })
            };
        });

        var images = [];
        Array.prototype.slice.call(parsed.body.querySelectorAll("img")).forEach(function (image, index) {
            var token = prefix + "IMAGE_" + index + "__";
            images.push({ token: token, markup: image.outerHTML });
            image.replaceWith(parsed.createTextNode(token));
        });

        var links = Object.create(null);
        Array.prototype.slice.call(parsed.body.querySelectorAll("a")).forEach(function (link, index) {
            var token = prefix + "LINK_" + index + "__";
            links[token] = {
                href: link.getAttribute("href"),
                title: link.getAttribute("title"),
                target: link.getAttribute("target"),
                rel: link.getAttribute("rel"),
                className: link.getAttribute("class")
            };
            link.setAttribute("href", token);
        });

        return {
            sourceText: parsed.body.innerHTML,
            images: images,
            links: links,
            elements: elements
        };
    }

    function createRichTextStructureError() {
        var error = new Error("Rich-text markup placeholders were not preserved.");
        error.code = "rich-text-structure";
        return error;
    }

    function sanitizeRichText(html, protection) {
        protection = protection || { images: [], links: Object.create(null), elements: [] };
        protection.images.forEach(function (image) {
            var occurrences = html.split(image.token).length - 1;
            if (occurrences !== 1) {
                throw createRichTextStructureError();
            }
            html = html.replace(image.token, image.markup);
        });

        var parsed = new DOMParser().parseFromString(html, "text/html");
        var allowedTags = {
            a: true, abbr: true, acronym: true, address: true, article: true, aside: true, b: true,
            bdi: true, bdo: true, blockquote: true, br: true, caption: true, cite: true,
            big: true, center: true, code: true, col: true, colgroup: true, data: true, dd: true, del: true,
            details: true, div: true, dl: true, dt: true, em: true, figcaption: true,
            figure: true, font: true, footer: true, h1: true, h2: true, h3: true, h4: true, h5: true,
            h6: true, header: true, hr: true, i: true, img: true, ins: true, kbd: true,
            li: true, main: true, mark: true, meter: true, ol: true, p: true,
            picture: true, pre: true, progress: true, q: true, rp: true, rt: true,
            ruby: true, s: true, samp: true, section: true, small: true, source: true,
            span: true, strong: true, sub: true, summary: true, sup: true, table: true,
            tbody: true, td: true, tfoot: true, th: true, thead: true, time: true,
            strike: true, tr: true, tt: true, u: true, ul: true, "var": true, wbr: true
        };
        var discardTags = {
            applet: true, audio: true, base: true, button: true, canvas: true, embed: true,
            form: true, frame: true, frameset: true, iframe: true, input: true, link: true,
            math: true, meta: true, object: true, option: true, portal: true, script: true,
            select: true, style: true, svg: true, template: true, textarea: true, video: true
        };
        var globalAttributes = {
            class: true, dir: true, height: true, id: true, lang: true,
            placeholder: true, role: true, style: true, title: true, translate: true, width: true
        };
        var tagAttributes = {
            a: { href: true, hreflang: true, rel: true, target: true, type: true },
            blockquote: { cite: true },
            caption: { align: true },
            col: { span: true, width: true },
            colgroup: { span: true, width: true },
            data: { value: true },
            del: { cite: true, datetime: true },
            details: { open: true },
            font: { color: true, face: true, size: true },
            hr: { align: true, noshade: true, size: true, width: true },
            img: {
                alt: true, decoding: true, height: true, loading: true, sizes: true,
                src: true, srcset: true, width: true
            },
            ins: { cite: true, datetime: true },
            li: { value: true },
            meter: { high: true, low: true, max: true, min: true, optimum: true, value: true },
            ol: { reversed: true, start: true, type: true },
            progress: { max: true, value: true },
            q: { cite: true },
            source: { height: true, media: true, sizes: true, src: true, srcset: true, type: true, width: true },
            table: {
                align: true, border: true, cellpadding: true, cellspacing: true,
                summary: true, width: true
            },
            td: {
                abbr: true, align: true, colspan: true, headers: true, height: true,
                rowspan: true, scope: true, valign: true, width: true
            },
            th: {
                abbr: true, align: true, colspan: true, headers: true, height: true,
                rowspan: true, scope: true, valign: true, width: true
            },
            time: { datetime: true },
            tr: { align: true, valign: true }
        };
        var allowedStyleProperties = {
            "background-color": true, border: true, "border-bottom": true,
            "border-bottom-color": true, "border-bottom-style": true, "border-bottom-width": true,
            "border-collapse": true, "border-color": true, "border-radius": true, "border-left": true,
            "border-left-color": true, "border-left-style": true, "border-left-width": true,
            "border-right": true, "border-right-color": true, "border-right-style": true,
            "border-right-width": true, "border-spacing": true, "border-style": true,
            "border-top": true, "border-top-color": true, "border-top-style": true,
            "border-top-width": true, "border-width": true, color: true,
            "font-family": true, "font-size": true, "font-style": true, "font-variant": true, "font-weight": true,
            height: true, "letter-spacing": true, "line-height": true, margin: true,
            "margin-bottom": true, "margin-left": true, "margin-right": true, "margin-top": true,
            "max-height": true, "max-width": true, "min-height": true, "min-width": true,
            padding: true, "padding-bottom": true, "padding-left": true,
            "padding-right": true, "padding-top": true, "table-layout": true,
            "text-align": true, "text-decoration": true, "text-decoration-color": true,
            "text-decoration-line": true, "text-decoration-style": true, "text-indent": true,
            "text-transform": true, "vertical-align": true, "white-space": true,
            width: true, "word-break": true, "word-spacing": true, "overflow-wrap": true,
            "list-style-position": true, "list-style-type": true, "caption-side": true
        };

        function safeHref(value, allowTelephone) {
            try {
                var protocol = new URL(value, window.location.href).protocol.toLowerCase();
                return protocol === "http:"
                    || protocol === "https:"
                    || protocol === "mailto:"
                    || (allowTelephone && protocol === "tel:");
            } catch (error) {
                return false;
            }
        }

        function safeImageSource(value) {
            try {
                var protocol = new URL(value, window.location.href).protocol.toLowerCase();
                return protocol === "http:" || protocol === "https:";
            } catch (error) {
                return false;
            }
        }

        function safeSrcset(value) {
            if (!value.trim()) {
                return true;
            }
            return value.split(",").every(function (candidate) {
                var source = candidate.trim().split(/\s+/)[0];
                return source && safeImageSource(source);
            });
        }

        function safeStyle(value) {
            if (/(url\s*\(|expression\s*\(|@import|javascript\s*:|behavior\s*:|-moz-binding)/i.test(value)) {
                return false;
            }

            var probe = document.createElement("span");
            probe.setAttribute("style", value);
            var style = probe.style;
            for (var index = 0; index < style.length; index++) {
                var property = style.item(index).toLowerCase();
                var propertyValue = style.getPropertyValue(property);
                if (!allowedStyleProperties[property]
                    || /[<>]/.test(propertyValue)
                    || /(url\s*\(|expression\s*\(|javascript\s*:)/i.test(propertyValue)) {
                    return false;
                }
            }
            return true;
        }

        function safeAttribute(tagName, name, value) {
            if (name.slice(0, 2) === "on" || name === "srcdoc") {
                return false;
            }
            if (!globalAttributes[name]
                && !/^aria-[a-z][a-z0-9-]*$/.test(name)
                && !/^data-[a-z][a-z0-9_.:-]*$/.test(name)
                && !(tagAttributes[tagName] && tagAttributes[tagName][name])) {
                return false;
            }
            if (name === "href") {
                return tagName === "a" && safeHref(value, true);
            }
            if (name === "cite") {
                return safeHref(value);
            }
            if (name === "src") {
                return (tagName === "img" || tagName === "source") && safeImageSource(value);
            }
            if (name === "srcset") {
                return (tagName === "img" || tagName === "source") && safeSrcset(value);
            }
            if (name === "target") {
                return value === "_blank" || value === "_self";
            }
            if (name === "rel") {
                var safeRelTokens = {
                    author: true, external: true, help: true, license: true, next: true,
                    nofollow: true, noopener: true, noreferrer: true, prev: true,
                    search: true, tag: true, ugc: true, sponsored: true
                };
                return value.split(/\s+/).every(function (token) {
                    return !token || safeRelTokens[token.toLowerCase()];
                });
            }
            if (name === "loading") {
                return value === "eager" || value === "lazy";
            }
            if (name === "decoding") {
                return value === "async" || value === "sync" || value === "auto";
            }
            if (name === "dir") {
                return value === "ltr" || value === "rtl" || value === "auto";
            }
            if (name === "style") {
                return safeStyle(value);
            }
            return true;
        }

        var anchors = Array.prototype.slice.call(parsed.body.querySelectorAll("a"));
        var seenLinks = Object.create(null);
        if (anchors.length !== Object.keys(protection.links).length) {
            throw createRichTextStructureError();
        }
        anchors.forEach(function (anchor) {
            var token = anchor.getAttribute("href");
            var original = protection.links[token];
            if (!original || seenLinks[token]) {
                throw createRichTextStructureError();
            }
            seenLinks[token] = true;
            anchor.setAttribute("data-cheapskate-link-token", token);
        });
        Object.keys(protection.links).forEach(function (token) {
            if (!seenLinks[token]) {
                throw createRichTextStructureError();
            }
        });

        if (parsed.body.querySelectorAll("img").length !== protection.images.length) {
            throw createRichTextStructureError();
        }

        var outputElements = Array.prototype.slice.call(parsed.body.querySelectorAll("*"));
        if (outputElements.length !== protection.elements.length) {
            throw createRichTextStructureError();
        }
        var mutableTextAttributes = {
            alt: true,
            "aria-label": true,
            placeholder: true,
            title: true
        };
        outputElements.forEach(function (element, index) {
            var original = protection.elements[index];
            var tagName = element.tagName.toLowerCase();
            if (tagName !== original.tagName) {
                throw createRichTextStructureError();
            }

            var generatedTextAttributes = Object.create(null);
            Object.keys(mutableTextAttributes).forEach(function (name) {
                if (element.hasAttribute(name)) {
                    generatedTextAttributes[name] = element.getAttribute(name);
                }
            });
            Array.prototype.slice.call(element.attributes).forEach(function (attribute) {
                element.removeAttribute(attribute.name);
            });
            original.attributes.forEach(function (attribute) {
                var name = attribute.name;
                var value = mutableTextAttributes[name]
                    && Object.prototype.hasOwnProperty.call(generatedTextAttributes, name)
                    ? generatedTextAttributes[name]
                    : attribute.value;
                if (safeAttribute(tagName, name, value)) {
                    element.setAttribute(name, value);
                }
            });
        });

        function sanitizeChildren(parent) {
            Array.prototype.slice.call(parent.childNodes).forEach(function (node) {
                if (node.nodeType === 8) {
                    node.remove();
                    return;
                }
                if (node.nodeType !== 1) {
                    return;
                }

                var tag = node.tagName.toLowerCase();
                if (!allowedTags[tag]) {
                    if (discardTags[tag]) {
                        node.remove();
                    } else {
                        while (node.firstChild) {
                            parent.insertBefore(node.firstChild, node);
                        }
                        node.remove();
                    }
                    return;
                }

                Array.prototype.slice.call(node.attributes).forEach(function (attribute) {
                    if (!safeAttribute(tag, attribute.name, attribute.value)) {
                        node.removeAttribute(attribute.name);
                    }
                });
                sanitizeChildren(node);
            });
        }

        sanitizeChildren(parsed.body);
        return parsed.body.innerHTML;
    }

    var api = {
        strings: strings,
        getAvailability: getAvailability,
        getContentLink: getContentLink,
        attachButton: attachButton,
        attachTinyMceButton: function (button, editor, getLink) {
            attachButton(button, createTinyMceAdapter(editor), getLink);
        }
    };

    window.cheapskateAiAssistant = api;
    return api;
});
