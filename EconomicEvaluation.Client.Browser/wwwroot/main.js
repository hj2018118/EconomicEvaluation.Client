﻿const boot = globalThis.EconomicEvaluationBoot ?? {
    setStatus() { },
    markReady() { },
    markError() { }
};

function setBootStatus(message) {
    try {
        boot.setStatus(message);
    } catch {
    }
}

function markBootReady() {
    try {
        boot.markReady();
    } catch {
    }
}

function markBootError(message) {
    try {
        boot.markError(message);
    } catch {
    }
}

setBootStatus("正在加载 WebAssembly 运行环境...");

const { dotnet } = await import("./_framework/dotnet.js");

const is_browser = typeof window != "undefined";
if (!is_browser) throw new Error(`Expected to be running in a browser`);

let economicEvaluationLastError = null;
let economicEvaluationPickedFileHandle = null;
let economicMathClientLogIngestUrl = null;
let economicMathClientLogQueue = [];
const economicMathClientSessionId = (() => {
    try {
        if (globalThis.crypto && globalThis.crypto.randomUUID) return globalThis.crypto.randomUUID();
    } catch {
    }
    return `${Date.now()}-${Math.random().toString(16).slice(2)}`;
})();

function parseConfigXml(xml) {
    try {
        if (!xml) return null;
        const map = {};
        const re = /<add\s+key="([^"]+)"\s+value="([^"]*)"\s*\/>/g;
        let m;
        while ((m = re.exec(xml)) !== null) {
            map[m[1]] = m[2];
        }
        return map;
    } catch {
        return null;
    }
}

function replaceConfigValue(xml, key, value) {
    try {
        if (!xml) return xml;
        const escapedKey = String(key).replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
        const escapedValue = String(value ?? "")
            .replace(/&/g, "&amp;")
            .replace(/"/g, "&quot;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;");
        const re = new RegExp(`(<add\\s+key="${escapedKey}"\\s+value=")[^"]*("\\s*\\/>)`);
        return re.test(xml) ? xml.replace(re, `$1${escapedValue}$2`) : xml;
    } catch {
        return xml;
    }
}

function normalizeConfigXml(xml) {
    try {
        if (!xml) return xml;
        const cfg = parseConfigXml(xml);
        if (!cfg) return xml;
        const baseUrlRaw = (cfg["ServerBaseUrl"] ?? "").trim();
        if (baseUrlRaw.length === 0 || baseUrlRaw === "__ORIGIN__") {
            return replaceConfigValue(xml, "ServerBaseUrl", globalThis.location.origin);
        }
        return xml;
    } catch {
        return xml;
    }
}

function setClientLogConfig(xml) {
    try {
        const cfg = parseConfigXml(xml);
        if (!cfg) return;
        const enabled = String(cfg["ClientLogEnabled"] ?? "true").toLowerCase() === "true";
        if (!enabled) return;
        const baseUrlRaw = (cfg["ServerBaseUrl"] ?? "").trim();
        const baseUrl = baseUrlRaw.length > 0 ? baseUrlRaw : globalThis.location.origin;
        let path = (cfg["ClientLogIngestPath"] ?? "/api/client-logs").trim();
        if (!path.startsWith("/")) path = "/" + path;
        economicMathClientLogIngestUrl = `${baseUrl}${path}`;
        void flushClientLogs();
    } catch {
    }
}

function enqueueClientLog(entry) {
    try {
        if (!entry) return;
        economicMathClientLogQueue.push(entry);
        if (economicMathClientLogQueue.length > 200) economicMathClientLogQueue.splice(0, economicMathClientLogQueue.length - 200);
        void flushClientLogs();
    } catch {
    }
}

async function flushClientLogs() {
    try {
        if (!economicMathClientLogIngestUrl) return;
        if (economicMathClientLogQueue.length === 0) return;
        const batch = economicMathClientLogQueue.splice(0, 20);
        await fetch(economicMathClientLogIngestUrl, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify(batch),
            keepalive: true
        });
        if (economicMathClientLogQueue.length > 0) {
            setTimeout(() => { void flushClientLogs(); }, 0);
        }
    } catch {
    }
}

function toLogEntry(level, evt, message, data) {
    try {
        return {
            TimestampUtc: new Date().toISOString(),
            Level: level || "Error",
            Category: "js",
            Event: evt || "js.error",
            Message: message || "",
            Exception: data && data.stack ? String(data.stack) : null,
            Data: {
                ...(data || {}),
                url: String(globalThis.location.href || ""),
                userAgent: String(globalThis.navigator && globalThis.navigator.userAgent ? globalThis.navigator.userAgent : ""),
                sessionId: economicMathClientSessionId
            },
            SessionId: economicMathClientSessionId,
            Platform: "Browser"
        };
    } catch {
        return null;
    }
}

try {
    globalThis.addEventListener("error", (e) => {
        try {
            const err = e && e.error ? e.error : null;
            const message = err && err.message ? err.message : (e && e.message ? e.message : "window.error");
            const entry = toLogEntry("Error", "js.window.error", message, {
                name: err && err.name ? String(err.name) : null,
                stack: err && err.stack ? String(err.stack) : null,
                filename: e && e.filename ? String(e.filename) : null,
                lineno: e && e.lineno ? Number(e.lineno) : null,
                colno: e && e.colno ? Number(e.colno) : null
            });
            if (entry) enqueueClientLog(entry);
        } catch {
        }
    });
    globalThis.addEventListener("unhandledrejection", (e) => {
        try {
            const reason = e && e.reason ? e.reason : null;
            const message = reason && reason.message ? reason.message : String(reason || "unhandledrejection");
            const entry = toLogEntry("Error", "js.unhandledrejection", message, {
                name: reason && reason.name ? String(reason.name) : null,
                stack: reason && reason.stack ? String(reason.stack) : null
            });
            if (entry) enqueueClientLog(entry);
        } catch {
        }
    });
} catch {
}

function setEconomicEvaluationLastError(err) {
    try {
        if (!err) {
            economicEvaluationLastError = null;
            return;
        }
        const name = err?.name ?? err?.constructor?.name ?? 'Error';
        const message = err?.message ?? String(err);
        economicEvaluationLastError = `${name} ${message}`.trim();
    } catch {
        economicEvaluationLastError = 'UnknownError';
    }
}

globalThis.EconomicEvaluationCredentials_get = (key) => {
    try {
        const v = globalThis.localStorage?.getItem(key);
        setEconomicEvaluationLastError(null);
        return v;
    } catch (e) {
        setEconomicEvaluationLastError(e);
        return null;
    }
};

globalThis.EconomicEvaluationCredentials_set = (key, value) => {
    try {
        globalThis.localStorage?.setItem(key, value);
        setEconomicEvaluationLastError(null);
    } catch (e) {
        setEconomicEvaluationLastError(e);
    }
};

globalThis.EconomicEvaluationCredentials_remove = (key) => {
    try {
        globalThis.localStorage?.removeItem(key);
        setEconomicEvaluationLastError(null);
    } catch (e) {
        setEconomicEvaluationLastError(e);
    }
};

globalThis.EconomicEvaluationCredentials_getLastError = () => {
    return economicEvaluationLastError;
};

globalThis.EconomicEvaluationFilePicker_pickTextFile = (accept) => {
    return new Promise((resolve) => {
        try {
            economicEvaluationPickedFileHandle = null;

            if (globalThis.showOpenFilePicker) {
                (async () => {
                    try {
                        const accepts = accept ? String(accept).split(',').map(s => s.trim()).filter(Boolean) : [];
                        const types = accepts.length > 0 ? [{
                            description: 'File',
                            accept: { '*/*': accepts.filter(x => x.startsWith('.')) }
                        }] : undefined;
                        const [handle] = await globalThis.showOpenFilePicker({
                            multiple: false,
                            types,
                            excludeAcceptAllOption: false
                        });
                        if (handle?.requestPermission) {
                            try {
                                await handle.requestPermission({ mode: 'readwrite' });
                            } catch {
                            }
                        }
                        const file = await handle.getFile();
                        const content = await file.text();
                        economicEvaluationPickedFileHandle = handle;
                        setEconomicEvaluationLastError(null);
                        resolve(JSON.stringify({ name: file.name, content }));
                    } catch (e) {
                        setEconomicEvaluationLastError(e);
                        resolve(null);
                    }
                })();
                return;
            }

            const input = document.createElement('input');
            input.type = 'file';
            if (accept) input.accept = accept;
            input.style.display = 'none';

            const cleanup = (result) => {
                try {
                    input.value = '';
                    input.remove();
                } catch {
                }
                resolve(result);
            };

            input.addEventListener('change', () => {
                try {
                    const file = input.files && input.files.length > 0 ? input.files[0] : null;
                    if (!file) {
                        cleanup(null);
                        return;
                    }

                    const reader = new FileReader();
                    reader.onload = () => {
                        try {
                            setEconomicEvaluationLastError(null);
                            const content = typeof reader.result === 'string' ? reader.result : '';
                            economicEvaluationPickedFileHandle = null;
                            cleanup(JSON.stringify({ name: file.name, content }));
                        } catch (e) {
                            setEconomicEvaluationLastError(e);
                            cleanup(null);
                        }
                    };
                    reader.onerror = () => {
                        const err = reader.error ?? new Error('FileReaderError');
                        setEconomicEvaluationLastError(err);
                        cleanup(null);
                    };
                    reader.readAsText(file);
                } catch (e) {
                    setEconomicEvaluationLastError(e);
                    cleanup(null);
                }
            }, { once: true });

            document.body.appendChild(input);
            input.click();
        } catch (e) {
            setEconomicEvaluationLastError(e);
            resolve(null);
        }
    });
};

let economicEvaluationPickInProgress = false;
let economicEvaluationPickedTextFileResult = null;

globalThis.EconomicEvaluationFilePicker_hasWriteHandle = () => {
    return !!economicEvaluationPickedFileHandle;
};

globalThis.EconomicEvaluationFilePicker_writePickedText = async (text, mime) => {
    try {
        if (!economicEvaluationPickedFileHandle) return false;
        if (economicEvaluationPickedFileHandle.queryPermission) {
            let perm = 'granted';
            try {
                perm = await economicEvaluationPickedFileHandle.queryPermission({ mode: 'readwrite' });
            } catch {
                perm = 'granted';
            }
            if (perm !== 'granted' && economicEvaluationPickedFileHandle.requestPermission) {
                try {
                    perm = await economicEvaluationPickedFileHandle.requestPermission({ mode: 'readwrite' });
                } catch {
                    perm = 'denied';
                }
            }
            if (perm !== 'granted') return false;
        }
        const resolvedMime = (mime && String(mime).trim().length > 0) ? String(mime) : 'text/plain;charset=utf-8';
        const writable = await economicEvaluationPickedFileHandle.createWritable();
        await writable.write(new Blob([text ?? ''], { type: resolvedMime }));
        await writable.close();
        setEconomicEvaluationLastError(null);
        return true;
    } catch (e) {
        setEconomicEvaluationLastError(e);
        return false;
    }
};

globalThis.EconomicEvaluationFilePicker_saveTextAs = async (suggestedFileName, text, mime) => {
    try {
        if (!globalThis.showSaveFilePicker) return null;
        const resolvedMime = (mime && String(mime).trim().length > 0) ? String(mime) : 'text/plain;charset=utf-8';
        const handle = await globalThis.showSaveFilePicker({
            suggestedName: suggestedFileName || 'project.json',
            types: [{
                description: 'JSON',
                accept: { 'application/json': ['.json'] }
            }],
            excludeAcceptAllOption: false
        });
        const writable = await handle.createWritable();
        await writable.write(new Blob([text ?? ''], { type: resolvedMime }));
        await writable.close();
        economicEvaluationPickedFileHandle = handle;
        setEconomicEvaluationLastError(null);
        const file = await handle.getFile();
        return file?.name ?? (suggestedFileName || 'project.json');
    } catch (e) {
        setEconomicEvaluationLastError(e);
        return null;
    }
};

globalThis.EconomicEvaluationFilePicker_beginPickTextFile = (accept) => {
    if (economicEvaluationPickInProgress) return false;

    economicEvaluationPickInProgress = true;
    economicEvaluationPickedTextFileResult = null;

    try {
        const input = document.createElement('input');
        input.type = 'file';
        if (accept) input.accept = accept;
        input.style.display = 'none';

        const finalize = (result, err) => {
            try {
                input.value = '';
                input.remove();
            } catch {
            }
            if (err) setEconomicEvaluationLastError(err); else setEconomicEvaluationLastError(null);
            economicEvaluationPickedTextFileResult = result;
            economicEvaluationPickInProgress = false;
        };

        input.addEventListener('change', () => {
            try {
                const file = input.files && input.files.length > 0 ? input.files[0] : null;
                if (!file) {
                    finalize('', null);
                    return;
                }

                const reader = new FileReader();
                reader.onload = () => {
                    try {
                        const content = typeof reader.result === 'string' ? reader.result : '';
                        finalize(JSON.stringify({ name: file.name, content }), null);
                    } catch (e) {
                        finalize(null, e);
                    }
                };
                reader.onerror = () => {
                    const err = reader.error ?? new Error('FileReaderError');
                    finalize(null, err);
                };
                reader.readAsText(file);
            } catch (e) {
                finalize(null, e);
            }
        }, { once: true });

        document.body.appendChild(input);
        input.click();
        return true;
    } catch (e) {
        setEconomicEvaluationLastError(e);
        economicEvaluationPickInProgress = false;
        economicEvaluationPickedTextFileResult = null;
        return false;
    }
};

globalThis.EconomicEvaluationFilePicker_isPicking = () => {
    return economicEvaluationPickInProgress;
};

globalThis.EconomicEvaluationFilePicker_takeResult = () => {
    const r = economicEvaluationPickedTextFileResult;
    economicEvaluationPickedTextFileResult = null;
    return r;
};

globalThis.EconomicEvaluationFilePicker_peekResult = () => {
    return economicEvaluationPickedTextFileResult;
};

globalThis.EconomicEvaluationFilePicker_cancelPick = () => {
    economicEvaluationPickInProgress = false;
    economicEvaluationPickedTextFileResult = null;
};

let economicEvaluationPrompt = null;
let economicEvaluationPromptButton = null;
let economicEvaluationPromptAccept = null;

globalThis.EconomicEvaluationFilePicker_showPrompt = (accept, buttonText) => {
    try {
        economicEvaluationPromptAccept = accept || null;

        if (!economicEvaluationPrompt) {
            const host = document.createElement('div');
            host.style.position = 'fixed';
            host.style.right = '16px';
            host.style.bottom = '16px';
            host.style.zIndex = '2147483647';
            host.style.display = 'none';

            const btn = document.createElement('button');
            btn.type = 'button';
            btn.style.fontSize = '14px';
            btn.style.padding = '10px 12px';
            btn.style.borderRadius = '10px';
            btn.style.border = '1px solid rgba(0,0,0,0.15)';
            btn.style.background = '#ffffff';
            btn.style.boxShadow = '0 10px 30px rgba(0,0,0,0.18)';
            btn.style.cursor = 'pointer';

            btn.addEventListener('click', async () => {
                try {
                    const result = await globalThis.EconomicEvaluationFilePicker_pickTextFile(economicEvaluationPromptAccept);
                    economicEvaluationPickedTextFileResult = result === null ? '' : result;
                } catch (e) {
                    setEconomicEvaluationLastError(e);
                    economicEvaluationPickedTextFileResult = null;
                } finally {
                    host.style.display = 'none';
                }
            });

            host.appendChild(btn);
            document.body.appendChild(host);
            economicEvaluationPrompt = host;
            economicEvaluationPromptButton = btn;
        }

        economicEvaluationPickedTextFileResult = null;
        economicEvaluationPromptButton.textContent = buttonText || '选择文件';
        economicEvaluationPrompt.style.display = 'block';
        setEconomicEvaluationLastError(null);
        return true;
    } catch (e) {
        setEconomicEvaluationLastError(e);
        return false;
    }
};

globalThis.EconomicEvaluationFilePicker_hidePrompt = () => {
    try {
        if (economicEvaluationPrompt) economicEvaluationPrompt.style.display = 'none';
    } catch {
    }
};

let economicEvaluationOverlay = null;
let economicEvaluationOverlayCard = null;
let economicEvaluationOverlayAccept = null;

globalThis.EconomicEvaluationFilePicker_showOverlay = (accept, buttonText) => {
    try {
        economicEvaluationOverlayAccept = accept || null;

        if (!economicEvaluationOverlay) {
            const overlay = document.createElement('div');
            overlay.style.position = 'fixed';
            overlay.style.inset = '0';
            overlay.style.zIndex = '2147483647';
            overlay.style.display = 'none';
            overlay.style.alignItems = 'center';
            overlay.style.justifyContent = 'center';
            overlay.style.background = 'rgba(0,0,0,0.10)';
            overlay.style.backdropFilter = 'blur(2px)';

            const card = document.createElement('div');
            card.style.width = 'min(520px, calc(100vw - 32px))';
            card.style.padding = '18px';
            card.style.borderRadius = '14px';
            card.style.border = '2px dashed rgba(17,24,39,0.22)';
            card.style.background = '#ffffff';
            card.style.boxShadow = '0 18px 50px rgba(0,0,0,0.22)';
            card.style.cursor = 'pointer';
            card.style.userSelect = 'none';
            card.style.display = 'flex';
            card.style.flexDirection = 'column';
            card.style.gap = '10px';

            const title = document.createElement('div');
            title.style.fontSize = '16px';
            title.style.fontWeight = '600';
            title.style.color = '#111827';
            title.textContent = buttonText || '选择文件';

            const desc = document.createElement('div');
            desc.style.fontSize = '13px';
            desc.style.color = 'rgba(17,24,39,0.75)';
            desc.textContent = '点击此处选择，或将文件拖拽到此处';

            const hint = document.createElement('div');
            hint.style.fontSize = '12px';
            hint.style.color = 'rgba(17,24,39,0.55)';
            hint.textContent = '按 Esc 键取消';

            const readFile = (file) => {
                return new Promise((resolve, reject) => {
                    try {
                        const reader = new FileReader();
                        reader.onload = () => {
                            try {
                                const content = typeof reader.result === 'string' ? reader.result : '';
                                resolve(JSON.stringify({ name: file.name || 'file', content }));
                            } catch (e) {
                                reject(e);
                            }
                        };
                        reader.onerror = () => {
                            reject(reader.error ?? new Error('FileReaderError'));
                        };
                        reader.readAsText(file);
                    } catch (e) {
                        reject(e);
                    }
                });
            };

            const tryPick = async () => {
                try {
                    const result = await globalThis.EconomicEvaluationFilePicker_pickTextFile(economicEvaluationOverlayAccept);
                    economicEvaluationPickedTextFileResult = result === null ? '' : result;
                    setEconomicEvaluationLastError(null);
                } catch (e) {
                    setEconomicEvaluationLastError(e);
                    economicEvaluationPickedTextFileResult = null;
                } finally {
                    overlay.style.display = 'none';
                }
            };

            card.addEventListener('click', (e) => {
                e.preventDefault();
                e.stopPropagation();
                void tryPick();
            });

            overlay.addEventListener('click', () => {
                economicEvaluationPickedTextFileResult = '';
                overlay.style.display = 'none';
            });

            overlay.addEventListener('dragover', (e) => {
                e.preventDefault();
                card.style.borderColor = 'rgba(59,130,246,0.8)';
                overlay.style.background = 'rgba(59,130,246,0.10)';
            });
            overlay.addEventListener('dragleave', () => {
                card.style.borderColor = 'rgba(17,24,39,0.22)';
                overlay.style.background = 'rgba(0,0,0,0.10)';
            });
            overlay.addEventListener('drop', async (e) => {
                e.preventDefault();
                e.stopPropagation();
                try {
                    const dt = e.dataTransfer;
                    const item = dt && dt.items && dt.items.length > 0 ? dt.items[0] : null;
                    if (item?.getAsFileSystemHandle) {
                        try {
                            const handle = await item.getAsFileSystemHandle();
                            if (handle?.kind === 'file') {
                                if (handle?.requestPermission) {
                                    try {
                                        await handle.requestPermission({ mode: 'readwrite' });
                                    } catch {
                                    }
                                }
                                const file = await handle.getFile();
                                const content = await file.text();
                                economicEvaluationPickedFileHandle = handle;
                                economicEvaluationPickedTextFileResult = JSON.stringify({ name: file.name || 'file', content });
                                setEconomicEvaluationLastError(null);
                                overlay.style.display = 'none';
                                card.style.borderColor = 'rgba(17,24,39,0.22)';
                                overlay.style.background = 'rgba(0,0,0,0.10)';
                                return;
                            }
                        } catch {
                        }
                    }

                    const file = dt && dt.files && dt.files.length > 0 ? dt.files[0] : null;
                    if (!file) {
                        economicEvaluationPickedTextFileResult = '';
                        overlay.style.display = 'none';
                        return;
                    }
                    const result = await readFile(file);
                    economicEvaluationPickedFileHandle = null;
                    economicEvaluationPickedTextFileResult = result;
                    setEconomicEvaluationLastError(null);
                } catch (err) {
                    setEconomicEvaluationLastError(err);
                    economicEvaluationPickedTextFileResult = null;
                } finally {
                    overlay.style.display = 'none';
                    card.style.borderColor = 'rgba(17,24,39,0.22)';
                    overlay.style.background = 'rgba(0,0,0,0.10)';
                }
            });

            const onKeyDown = (e) => {
                try {
                    if (overlay.style.display !== 'none' && (e.key === 'Escape' || e.key === 'Esc')) {
                        economicEvaluationPickedTextFileResult = '';
                        overlay.style.display = 'none';
                    }
                } catch {
                }
            };
            document.addEventListener('keydown', onKeyDown);

            card.appendChild(title);
            card.appendChild(desc);
            card.appendChild(hint);
            overlay.appendChild(card);
            document.body.appendChild(overlay);
            economicEvaluationOverlay = overlay;
            economicEvaluationOverlayCard = card;
        }

        economicEvaluationPickedTextFileResult = null;
        const titleEl = economicEvaluationOverlayCard?.firstChild;
        if (titleEl && titleEl.textContent !== undefined) titleEl.textContent = buttonText || '选择文件';
        economicEvaluationOverlay.style.display = 'flex';
        setEconomicEvaluationLastError(null);
        return true;
    } catch (e) {
        setEconomicEvaluationLastError(e);
        return false;
    }
};

globalThis.EconomicEvaluationFilePicker_hideOverlay = () => {
    try {
        economicEvaluationPickedTextFileResult = '';
        if (economicEvaluationOverlay) economicEvaluationOverlay.style.display = 'none';
    } catch {
    }
};

globalThis.EconomicEvaluationDownload_downloadText = (fileName, text, mime) => {
    try {
        const resolvedMime = (mime && String(mime).trim().length > 0) ? mime : 'text/plain;charset=utf-8';
        const blob = new Blob([text ?? ''], { type: resolvedMime });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = fileName || 'download.txt';
        a.style.display = 'none';
        document.body.appendChild(a);
        a.click();
        a.remove();
        URL.revokeObjectURL(url);
        setEconomicEvaluationLastError(null);
    } catch (e) {
        setEconomicEvaluationLastError(e);
    }
};

globalThis.EconomicEvaluationDownload_downloadBytes = (fileName, bytes, mime) => {
    try {
        const resolvedMime = (mime && String(mime).trim().length > 0) ? mime : 'application/octet-stream';
        const blob = new Blob([bytes], { type: resolvedMime });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = fileName || 'download.bin';
        a.style.display = 'none';
        document.body.appendChild(a);
        a.click();
        a.remove();
        URL.revokeObjectURL(url);
        setEconomicEvaluationLastError(null);
    } catch (e) {
        setEconomicEvaluationLastError(e);
    }
};

function toBase64Utf8(text) {
    const bytes = new TextEncoder().encode(text);
    let binary = '';
    for (let i = 0; i < bytes.length; i++) binary += String.fromCharCode(bytes[i]);
    return btoa(binary);
}

async function tryLoadConfigXml() {
    try {
        const response = await fetch('./Configuration/economic_evaluation.config', { cache: 'no-store' });
        if (!response.ok) return null;
        const xml = normalizeConfigXml(await response.text());
        setClientLogConfig(xml);
        return xml && xml.trim().length > 0 ? xml : null;
    } catch {
        return null;
    }
}

const configXmlPromise = tryLoadConfigXml().then(
    (xml) => {
        setBootStatus("正在初始化登录界面...");
        return xml;
    },
    () => {
        setBootStatus("正在初始化登录界面...");
        return null;
    });

try {
    setBootStatus("正在启动应用...");

    const dotnetRuntime = await dotnet
        .withDiagnosticTracing(false)
        .withApplicationArgumentsFromQuery()
        .create();

    const config = dotnetRuntime.getConfig();

    const appArgs = [globalThis.location.href];
    const configXml = await configXmlPromise;
    if (configXml) appArgs.push(`--configBase64=${toBase64Utf8(configXml)}`);

    setBootStatus("正在渲染登录界面...");
    await dotnetRuntime.runMain(config.mainAssemblyName, appArgs);
    markBootReady();
} catch (error) {
    markBootError("登录页面加载失败，请刷新页面后重试。");
    throw error;
}
