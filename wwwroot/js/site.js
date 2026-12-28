// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

window.initCandidateAvatarPreview = function () {
    const fileInput = document.getElementById("AvatarFile");
    const urlInput = document.getElementById("AvatarUrlInput");
    const preview = document.getElementById("avatarPreview");
    const fallback = "/images/default-avatar.svg";

    if (!preview) return;

    if (fileInput) {
        fileInput.addEventListener("change", function (e) {
            const file = e.target.files && e.target.files[0];
            if (file) {
                const reader = new FileReader();
                reader.onload = function (ev) {
                    preview.src = ev.target.result;
                };
                reader.readAsDataURL(file);
            }
        });
    }

    if (urlInput) {
        urlInput.addEventListener("input", function () {
            if (fileInput && fileInput.files && fileInput.files.length > 0) return;
            const val = urlInput.value.trim();
            preview.src = val || fallback;
        });
    }
};

window.initCandidateOrderHelper = function (options) {
    const electionSelect = document.getElementById("ElectionId");
    const orderInput = document.getElementById("DisplayOrder");
    const hintEl = document.getElementById("displayOrderHint");

    if (!electionSelect || !orderInput || !hintEl) return;

    const excludeCandidateId = options && options.excludeCandidateId ? options.excludeCandidateId : null;
    const autoSetOnLoad = !!(options && options.autoSetOnLoad);
    let currentUsedOrders = [];
    let suggestedNextOrder = 1;

    function updateDuplicateWarning() {
        const val = parseInt(orderInput.value, 10);
        if (!electionSelect.value) {
            orderInput.classList.remove("is-invalid");
            hintEl.className = "form-text text-muted";
            hintEl.textContent = "Vị trí xếp trên phiếu (#1, #2...).";
            return;
        }

        if (!isNaN(val) && currentUsedOrders.includes(val)) {
            orderInput.classList.add("is-invalid");
            hintEl.className = "form-text text-danger fw-semibold";
            hintEl.innerHTML = `<i class="bi bi-exclamation-triangle-fill me-1"></i>Số #${val} đã có ứng cử viên sử dụng trong kỳ này! Gợi ý dùng số <strong>#${suggestedNextOrder}</strong>.`;
        } else {
            orderInput.classList.remove("is-invalid");
            hintEl.className = "form-text text-success";
            if (currentUsedOrders.length > 0) {
                hintEl.innerHTML = `<i class="bi bi-check-circle me-1"></i>Số hợp lệ (đã dùng: ${currentUsedOrders.map(n => "#" + n).join(", ")}).`;
            } else {
                hintEl.innerHTML = `<i class="bi bi-check-circle me-1"></i>Số hợp lệ (kỳ này chưa có ứng viên nào).`;
            }
        }
    }

    async function fetchOrderInfo(shouldAutoFill) {
        const electionId = electionSelect.value;
        if (!electionId) {
            currentUsedOrders = [];
            suggestedNextOrder = 1;
            updateDuplicateWarning();
            return;
        }

        try {
            let url = `/Candidates/GetNextDisplayOrder?electionId=${encodeURIComponent(electionId)}`;
            if (excludeCandidateId) {
                url += `&excludeCandidateId=${encodeURIComponent(excludeCandidateId)}`;
            }
            const res = await fetch(url);
            if (!res.ok) return;
            const data = await res.json();
            currentUsedOrders = Array.isArray(data.usedOrders) ? data.usedOrders : [];
            suggestedNextOrder = data.nextOrder || 1;

            if (shouldAutoFill) {
                orderInput.value = suggestedNextOrder;
            }
            updateDuplicateWarning();
        } catch {
            // Bỏ qua lỗi mạng tạm thời, Backend vẫn kiểm tra khi Submit
        }
    }

    electionSelect.addEventListener("change", function () {
        fetchOrderInfo(true);
    });

    orderInput.addEventListener("input", updateDuplicateWarning);
    orderInput.addEventListener("change", updateDuplicateWarning);

    if (electionSelect.value) {
        fetchOrderInfo(autoSetOnLoad);
    }
};

window.initPasswordToggles = function () {
    document.querySelectorAll(".toggle-password-btn").forEach(btn => {
        btn.addEventListener("click", function () {
            const targetId = btn.getAttribute("data-target");
            const input = document.getElementById(targetId);
            if (!input) return;

            const icon = btn.querySelector("i");
            if (input.type === "password") {
                input.type = "text";
                if (icon) {
                    icon.classList.remove("bi-eye");
                    icon.classList.add("bi-eye-slash");
                }
            } else {
                input.type = "password";
                if (icon) {
                    icon.classList.remove("bi-eye-slash");
                    icon.classList.add("bi-eye");
                }
            }
        });
    });
};

window.initCandidateAiHelper = function () {
    const bioInput = document.getElementById("Biography");
    const aiSummaryInput = document.getElementById("AiSummary");
    const nameInput = document.getElementById("FullName");
    const orgInput = document.getElementById("Organization");
    const campaignInput = document.getElementById("CampaignMessage");
    const pdfInput = document.getElementById("PdfProfileFile");
    const btnSummarize = document.getElementById("btnGenerateAiSummary");
    const btnExtractPdf = document.getElementById("btnExtractPdfAi");
    const feedbackEl = document.getElementById("aiStatusFeedback");
    const tokenInput = document.querySelector('input[name="__RequestVerificationToken"]');

    if (!bioInput || !aiSummaryInput || (!btnSummarize && !btnExtractPdf)) return;

    function setFeedback(type, html) {
        if (!feedbackEl) return;
        feedbackEl.className = `small mt-2 alert alert-${type} py-2 px-3 mb-0`;
        feedbackEl.innerHTML = html;
        feedbackEl.classList.remove("d-none");
    }

    async function callAiEndpoint(usePdf) {
        if (usePdf && (!pdfInput || !pdfInput.files || pdfInput.files.length === 0)) {
            setFeedback("warning", '<i class="bi bi-exclamation-circle me-1"></i>Vui lòng chọn một file PDF hồ sơ trước.');
            return;
        }

        const activeBtn = usePdf ? btnExtractPdf : btnSummarize;
        const originalHtml = activeBtn ? activeBtn.innerHTML : "";
        if (btnSummarize) btnSummarize.disabled = true;
        if (btnExtractPdf) btnExtractPdf.disabled = true;
        if (activeBtn) {
            activeBtn.innerHTML = '<span class="spinner-border spinner-border-sm me-1"></span>Đang xử lý AI...';
        }
        setFeedback("info", '<i class="bi bi-stars me-1"></i>Gemini AI đang đọc hồ sơ và tóm tắt trung lập theo 3 tiêu chí...');

        try {
            const formData = new FormData();
            if (tokenInput) formData.append("__RequestVerificationToken", tokenInput.value);
            formData.append("fullName", nameInput ? nameInput.value : "");
            formData.append("organization", orgInput ? orgInput.value : "");
            formData.append("rawBiography", bioInput.value || "");
            formData.append("campaignMessage", campaignInput ? campaignInput.value : "");
            if (usePdf && pdfInput && pdfInput.files[0]) {
                formData.append("pdfFile", pdfInput.files[0]);
            }

            const res = await fetch("/Candidates/ExtractAndSummarizeAi", {
                method: "POST",
                body: formData
            });
            const data = await res.json();

            if (data.extractedBiography) {
                bioInput.value = data.extractedBiography;
            }

            if (data.success && data.aiSummary) {
                aiSummaryInput.value = data.aiSummary;
                setFeedback("success", '<i class="bi bi-check-circle-fill me-1"></i>Đã tạo bản tóm tắt AI trung lập (3 điểm chính). Bạn có thể kiểm tra hoặc chỉnh sửa lại trước khi Lưu.');
            } else {
                setFeedback("danger", "");
    if (feedbackEl) {
        feedbackEl.innerHTML = '<i class="bi bi-exclamation-triangle-fill me-1"></i>';
        feedbackEl.appendChild(document.createTextNode(data.message || "Không thể tạo tóm tắt AI."));
    }
            }
        } catch {
            setFeedback("danger", '<i class="bi bi-wifi-off me-1"></i>Lỗi kết nối tới máy chủ khi gọi dịch vụ AI.');
        } finally {
            if (btnSummarize) btnSummarize.disabled = false;
            if (btnExtractPdf) btnExtractPdf.disabled = false;
            if (activeBtn) activeBtn.innerHTML = originalHtml;
        }
    }

    if (btnSummarize) {
        btnSummarize.addEventListener("click", () => callAiEndpoint(false));
    }
    if (btnExtractPdf) {
        btnExtractPdf.addEventListener("click", () => callAiEndpoint(true));
    }
};

window.initFloatingAiChat = function () {
    const launcherBtn = document.getElementById("aiChatLauncherBtn");
    const panel = document.getElementById("aiChatPanel");
    const closeBtn = document.getElementById("aiChatCloseBtn");
    const clearBtn = document.getElementById("aiChatClearBtn");
    const messagesEl = document.getElementById("aiChatMessages");
    const form = document.getElementById("aiChatForm");
    const input = document.getElementById("aiChatInput");
    const sendBtn = document.getElementById("aiChatSendBtn");

    if (!launcherBtn || !panel || !messagesEl || !form || !input) return;

    const widgetRoot = document.getElementById("aiChatWidget");
    const userScope = (widgetRoot && widgetRoot.getAttribute("data-user-key")) || "guest";
    const STORAGE_KEY = `voteportal_ai_chat_history_v1_${userScope}`;
    const OPEN_KEY = `voteportal_ai_chat_open_v1_${userScope}`;
    const WELCOME_MSG = "Xin chào! Tôi là Trợ lý AI Vote Portal. Bạn cần hỏi thông tin kỳ bầu cử đang mở, hồ sơ ứng cử viên hay hướng dẫn bỏ phiếu kín?";

    let history = [];
    try {
        const saved = sessionStorage.getItem(STORAGE_KEY);
        if (saved) history = JSON.parse(saved);
    } catch { history = []; }

    function saveHistory() {
        try {
            sessionStorage.setItem(STORAGE_KEY, JSON.stringify(history.slice(-16)));
        } catch { }
    }

    function escapeHtmlText(str) {
        return String(str || "")
            .replace(/&/g, "&amp;")
            .replace(/</g, "&lt;")
            .replace(/>/g, "&gt;")
            .replace(/"/g, "&quot;")
            .replace(/'/g, "&#39;");
    }

    function formatInlineMarkdown(escapedLine) {
        return escapedLine
            .replace(/`([^`]+)`/g, "<code>$1</code>")
            .replace(/\*\*([^*]+)\*\*/g, "<strong>$1</strong>")
            .replace(/(^|[\s(])\*([^*\n]+)\*(?=[\s).,!?:;]|$)/g, "$1<em>$2</em>");
    }

    function formatAiMarkdown(rawText) {
        const lines = String(rawText || "").replace(/\r\n/g, "\n").split("\n");
        const parts = [];
        let listType = null;

        function closeList() {
            if (listType) {
                parts.push(`</${listType}>`);
                listType = null;
            }
        }

        for (const rawLine of lines) {
            const trimmed = rawLine.trim();
            if (!trimmed) {
                closeList();
                continue;
            }

            const ulMatch = trimmed.match(/^(?:[-*•])\s+(.+)$/);
            if (ulMatch) {
                if (listType !== "ul") {
                    closeList();
                    parts.push("<ul>");
                    listType = "ul";
                }
                parts.push(`<li>${formatInlineMarkdown(escapeHtmlText(ulMatch[1]))}</li>`);
                continue;
            }

            const olMatch = trimmed.match(/^\d+\.\s+(.+)$/);
            if (olMatch) {
                if (listType !== "ol") {
                    closeList();
                    parts.push("<ol>");
                    listType = "ol";
                }
                parts.push(`<li>${formatInlineMarkdown(escapeHtmlText(olMatch[1]))}</li>`);
                continue;
            }

            closeList();
            const headingMatch = trimmed.match(/^#{1,4}\s+(.+)$/);
            const cleanLine = headingMatch ? headingMatch[1] : trimmed;
            parts.push(`<p>${formatInlineMarkdown(escapeHtmlText(cleanLine))}</p>`);
        }

        closeList();
        return parts.join("");
    }

    function appendMessageDom(role, text, isLoading) {
        const row = document.createElement("div");
        row.className = `ai-msg-row ${role === "user" ? "user" : "model"}`;

        if (role !== "user") {
            const avatar = document.createElement("img");
            avatar.src = "/images/ai-assistant-avatar.svg";
            avatar.alt = "AI";
            avatar.className = "ai-chat-avatar-xs rounded-circle border";
            row.appendChild(avatar);
        }

        const bubble = document.createElement("div");
        bubble.className = "ai-msg-bubble";
        if (isLoading) {
            bubble.innerHTML = '<span class="spinner-border spinner-border-sm text-primary me-2"></span>Đang suy nghĩ...';
        } else if (role === "user") {
            bubble.textContent = text;
        } else {
            bubble.innerHTML = formatAiMarkdown(text);
        }
        row.appendChild(bubble);

        messagesEl.appendChild(row);
        messagesEl.scrollTop = messagesEl.scrollHeight;
        return row;
    }

    function renderAll() {
        messagesEl.innerHTML = "";
        appendMessageDom("model", WELCOME_MSG, false);
        history.forEach(item => appendMessageDom(item.role, item.text, false));
    }

    function setOpen(open) {
        panel.classList.toggle("d-none", !open);
        try { sessionStorage.setItem(OPEN_KEY, open ? "1" : "0"); } catch { }
        if (open) {
            messagesEl.scrollTop = messagesEl.scrollHeight;
            setTimeout(() => input.focus(), 80);
        }
    }

    renderAll();
    try {
        if (sessionStorage.getItem(OPEN_KEY) === "1") {
            setOpen(true);
        }
    } catch { }

    launcherBtn.addEventListener("click", () => {
        setOpen(panel.classList.contains("d-none"));
    });

    if (closeBtn) {
        closeBtn.addEventListener("click", () => setOpen(false));
    }

    if (clearBtn) {
        clearBtn.addEventListener("click", () => {
            history = [];
            saveHistory();
            renderAll();
        });
    }

    document.querySelectorAll(".ai-quick-prompt").forEach(btn => {
        btn.addEventListener("click", () => {
            const promptText = btn.getAttribute("data-prompt");
            if (promptText) {
                input.value = promptText;
                form.dispatchEvent(new Event("submit", { cancelable: true }));
            }
        });
    });

    form.addEventListener("submit", async function (e) {
        e.preventDefault();
        const text = input.value.trim();
        if (!text || sendBtn.disabled) return;

        input.value = "";
        const priorHistory = history.slice(-8);
        history.push({ role: "user", text });
        saveHistory();
        appendMessageDom("user", text, false);

        const loadingRow = appendMessageDom("model", "", true);
        sendBtn.disabled = true;

        try {
            const tokenInput = form.querySelector('input[name="__RequestVerificationToken"]');
            const headers = { "Content-Type": "application/json" };
            if (tokenInput) headers["RequestVerificationToken"] = tokenInput.value;

            const res = await fetch("/api/ai/chat", {
                method: "POST",
                headers,
                body: JSON.stringify({
                    message: text,
                    history: priorHistory
                })
            });
            const data = await res.json();
            loadingRow.remove();

            if (res.ok && data.success && data.reply) {
                history.push({ role: "model", text: data.reply });
                saveHistory();
                appendMessageDom("model", data.reply, false);
            } else {
                appendMessageDom("model", data.message || "Xin lỗi, tôi chưa thể trả lời lúc này.", false);
            }
        } catch {
            loadingRow.remove();
            appendMessageDom("model", "Lỗi kết nối tới máy chủ. Vui lòng thử lại.", false);
        } finally {
            sendBtn.disabled = false;
            input.focus();
        }
    });
};

window.initThemeToggle = function () {
    const btn = document.getElementById("themeToggleBtn");
    const icon = document.getElementById("themeToggleIcon");
    if (!btn || !icon) return;

    function applyIcon(theme) {
        if (theme === "dark") {
            icon.className = "bi bi-sun-fill text-warning";
            btn.title = "Chuyển sang chế độ Sáng";
        } else {
            icon.className = "bi bi-moon-stars-fill text-primary";
            btn.title = "Chuyển sang chế độ Tối";
        }
    }

    const current = document.documentElement.getAttribute("data-bs-theme") || "light";
    applyIcon(current);

    btn.addEventListener("click", function () {
        const next = document.documentElement.getAttribute("data-bs-theme") === "dark" ? "light" : "dark";
        document.documentElement.setAttribute("data-bs-theme", next);
        try { localStorage.setItem("vp_theme", next); } catch { }
        applyIcon(next);
    });
};

window.initAutoToasts = function () {
    if (typeof bootstrap === "undefined") return;
    document.querySelectorAll(".vp-toast").forEach(el => {
        const toast = new bootstrap.Toast(el);
        toast.show();
    });
};

window.initGlobalConfirmModals = function () {
    const modalEl = document.getElementById("globalConfirmModal");
    if (!modalEl || typeof bootstrap === "undefined") return;

    const modalInstance = bootstrap.Modal.getOrCreateInstance(modalEl);
    const headingEl = document.getElementById("globalConfirmModalHeading");
    const iconEl = document.getElementById("globalConfirmModalIcon");
    const bodyEl = document.getElementById("globalConfirmModalBody");
    const proceedBtn = document.getElementById("globalConfirmModalProceedBtn");
    let pendingForm = null;

    document.addEventListener("submit", function (e) {
        const form = e.target;
        if (!(form instanceof HTMLFormElement)) return;
        const msg = form.getAttribute("data-confirm");
        if (!msg || form.dataset.confirmApproved === "1") return;

        e.preventDefault();
        pendingForm = form;

        const title = form.getAttribute("data-confirm-title") || "Xác nhận thao tác";
        const btnText = form.getAttribute("data-confirm-btn") || "Xác nhận";
        const variant = form.getAttribute("data-confirm-variant") || "primary";

        if (headingEl) headingEl.textContent = title;
        if (bodyEl) bodyEl.textContent = msg;
        if (proceedBtn) {
            proceedBtn.className = `btn btn-${variant} px-4 fw-semibold`;
            proceedBtn.textContent = btnText;
        }
        if (iconEl) {
            const iconClass = variant === "danger" ? "bi-exclamation-triangle-fill text-danger"
                : variant === "success" ? "bi-check-circle-fill text-success"
                : variant === "warning" ? "bi-exclamation-circle-fill text-warning"
                : "bi-question-circle-fill text-primary";
            iconEl.className = `bi ${iconClass}`;
        }

        modalInstance.show();
    });

    if (proceedBtn) {
        proceedBtn.addEventListener("click", function () {
            if (!pendingForm) return;
            const formToSubmit = pendingForm;
            pendingForm = null;
            formToSubmit.dataset.confirmApproved = "1";
            modalInstance.hide();
            formToSubmit.submit();
        });
    }
};

document.addEventListener("DOMContentLoaded", function () {
    if (window.initThemeToggle) window.initThemeToggle();
    if (window.initAutoToasts) window.initAutoToasts();
    if (window.initGlobalConfirmModals) window.initGlobalConfirmModals();
    if (window.initFloatingAiChat) window.initFloatingAiChat();
});
