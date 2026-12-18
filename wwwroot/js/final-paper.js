// Final paper upload: reuses the same member selector behaviour and FindStudents endpoint as the proposal form.
(function () {
    var page = document.querySelector('[data-final-paper-page]');
    if (!page) return;

    var form = page.querySelector('[data-final-paper-form]');
    var memberIds = form.querySelector('[data-selected-member-ids]');
    var memberSearch = form.querySelector('[data-member-search]');
    var memberAdd = form.querySelector('[data-member-add]');
    var suggestions = form.querySelector('[data-member-suggestions]');
    var selectedMembers = form.querySelector('[data-selected-members]');
    var memberFeedback = form.querySelector('[data-member-feedback]');
    var authorsDisplay = form.querySelector('[data-authors-display]');
    var searchUrl = page.getAttribute('data-search-url');
    var duplicateUrl = page.getAttribute('data-duplicate-url');
    var duplicateWarning = form.querySelector('[data-duplicate-warning]');
    var duplicateList = form.querySelector('[data-duplicate-list]');
    var duplicateAck = form.querySelector('[data-duplicate-ack]');
    var titleInput = form.querySelector('[data-duplicate-title]');
    var abstractInput = form.querySelector('[data-duplicate-abstract]');
    var mainAuthor = authorsDisplay ? authorsDisplay.value : '';
    var selected = Object.create(null);
    var selectedCandidate = null;
    var searchTimer = null;
    var duplicateTimer = null;

    function parseIds(value) {
        return (value || '').split(/[,;\s]+/).map(function (id) { return id.trim().toUpperCase(); }).filter(Boolean);
    }

    function setFeedback(message, isError) {
        memberFeedback.textContent = message || '';
        memberFeedback.classList.toggle('is-error', !!isError);
    }

    function updateMemberIds() {
        memberIds.value = Object.keys(selected).join(', ');
        memberIds.dispatchEvent(new Event('change', { bubbles: true }));
        updateAuthorsDisplay();
    }

    function updateAuthorsDisplay() {
        if (!authorsDisplay) return;
        var names = [mainAuthor].concat(Object.keys(selected).map(function (id) { return selected[id].fullName; }));
        authorsDisplay.value = names.filter(Boolean).join(', ');
    }

    function renderMembers() {
        selectedMembers.replaceChildren();
        Object.keys(selected).forEach(function (id) {
            var member = selected[id];
            var chip = document.createElement('div');
            chip.className = 'sr-member-chip';
            chip.dataset.memberId = member.idNumber;
            var detail = document.createElement('span');
            var name = document.createElement('strong');
            name.textContent = member.fullName;
            var number = document.createElement('small');
            number.textContent = member.idNumber;
            detail.append(name, number);
            var remove = document.createElement('button');
            remove.type = 'button';
            remove.dataset.removeMember = '';
            remove.setAttribute('aria-label', 'Remove ' + member.fullName);
            remove.textContent = '×';
            chip.append(detail, remove);
            selectedMembers.append(chip);
        });
        memberAdd.disabled = !selectedCandidate || Object.keys(selected).length >= 4;
    }

    function normalizeMember(member) {
        var idNumber = String(member.idNumber || '').trim().toUpperCase();
        return { idNumber: idNumber, fullName: String(member.fullName || idNumber) };
    }

    function renderSuggestions(list) {
        suggestions.replaceChildren();
        var available = list.map(normalizeMember).filter(function (member) {
            return member.idNumber && !selected[member.idNumber];
        });
        if (!available.length) {
            suggestions.hidden = true;
            return;
        }
        available.forEach(function (member) {
            var option = document.createElement('button');
            option.type = 'button';
            option.className = 'sr-member-suggestion';
            option.setAttribute('role', 'option');
            var name = document.createElement('strong');
            name.textContent = member.fullName;
            var id = document.createElement('small');
            id.textContent = member.idNumber;
            option.append(name, id);
            option.addEventListener('click', function () {
                selectedCandidate = member;
                memberAdd.disabled = Object.keys(selected).length >= 4;
                suggestions.hidden = true;
                memberSearch.value = member.fullName;
                setFeedback('Ready to add ' + member.fullName + '.', false);
                memberAdd.focus();
            });
            suggestions.append(option);
        });
        suggestions.hidden = false;
    }

    function fetchSuggestions(term) {
        fetch(searchUrl + '?term=' + encodeURIComponent(term), { credentials: 'same-origin' })
            .then(function (response) { return response.ok ? response.json() : []; })
            .then(renderSuggestions)
            .catch(function () { suggestions.hidden = true; });
    }

    function addSelectedMember() {
        if (!selectedCandidate) return;
        var member = normalizeMember(selectedCandidate);
        if (selected[member.idNumber]) {
            setFeedback(member.fullName + ' is already in the group.', true);
        } else if (Object.keys(selected).length >= 4) {
            setFeedback('You can add up to four group members.', true);
        } else {
            selected[member.idNumber] = member;
            renderMembers();
            updateMemberIds();
            setFeedback(member.fullName + ' was added to the group.', false);
        }
        selectedCandidate = null;
        memberSearch.value = '';
        memberAdd.disabled = true;
        suggestions.hidden = true;
        memberSearch.focus();
    }

    function findByIds(ids) {
        return Promise.all(ids.map(function (id) {
            return fetch(searchUrl + '?term=' + encodeURIComponent(id), { credentials: 'same-origin' })
                .then(function (response) { return response.ok ? response.json() : []; })
                .then(function (rows) {
                    var match = rows.map(normalizeMember).find(function (row) { return row.idNumber === id; });
                    return match || { idNumber: id, fullName: 'Student account not found' };
                })
                .catch(function () { return { idNumber: id, fullName: 'Student account could not be loaded' }; });
        }));
    }

    function checkDuplicates() {
        if (!duplicateUrl || !duplicateWarning) return;
        var title = titleInput.value.trim();
        var summary = abstractInput.value.trim();
        if (!title && !summary) {
            duplicateWarning.hidden = true;
            return;
        }
        fetch(duplicateUrl + '?title=' + encodeURIComponent(title) + '&abstractText=' + encodeURIComponent(summary),
            { credentials: 'same-origin' })
            .then(function (response) { return response.ok ? response.json() : []; })
            .then(function (matches) {
                duplicateList.replaceChildren();
                if (!Array.isArray(matches) || matches.length === 0) {
                    duplicateWarning.hidden = true;
                    if (duplicateAck) duplicateAck.checked = false;
                    return;
                }
                matches.forEach(function (match) {
                    var li = document.createElement('li');
                    var strong = document.createElement('strong');
                    strong.textContent = match.title;
                    var span = document.createElement('span');
                    span.textContent = 'Title ' + Math.round(match.titlePercent) + '% · Abstract ' + Math.round(match.abstractPercent) + '%';
                    li.append(strong, span);
                    duplicateList.append(li);
                });
                duplicateWarning.hidden = false;
                if (duplicateAck) duplicateAck.checked = false;
            })
            .catch(function () { });
    }

    memberSearch.addEventListener('input', function () {
        clearTimeout(searchTimer);
        selectedCandidate = null;
        memberAdd.disabled = true;
        setFeedback('', false);
        var term = memberSearch.value.trim();
        if (term.length < 2 || Object.keys(selected).length >= 4) {
            suggestions.hidden = true;
            if (Object.keys(selected).length >= 4) setFeedback('You can add up to four group members.', true);
            return;
        }
        searchTimer = setTimeout(function () { fetchSuggestions(term); }, 220);
    });

    memberAdd.addEventListener('click', addSelectedMember);
    memberSearch.addEventListener('keydown', function (event) {
        if (event.key === 'Enter' && selectedCandidate) {
            event.preventDefault();
            addSelectedMember();
        }
    });

    selectedMembers.addEventListener('click', function (event) {
        var remove = event.target.closest('[data-remove-member]');
        if (!remove) return;
        var chip = remove.closest('[data-member-id]');
        if (!chip) return;
        delete selected[chip.dataset.memberId];
        renderMembers();
        updateMemberIds();
        setFeedback('Member removed from the group.', false);
    });

    document.addEventListener('click', function (event) {
        if (!event.target.closest('[data-member-picker]')) suggestions.hidden = true;
    });

    [titleInput, abstractInput].forEach(function (input) {
        input.addEventListener('input', function () {
            clearTimeout(duplicateTimer);
            duplicateTimer = setTimeout(checkDuplicates, 500);
        });
    });

    form.addEventListener('submit', function (event) {
        if (duplicateWarning && !duplicateWarning.hidden && duplicateAck && !duplicateAck.checked) {
            event.preventDefault();
            duplicateAck.focus();
            duplicateAck.reportValidity();
            setFeedback('Review the duplicate warning and tick the confirmation box to continue.', true);
        }
    });

    var initialIds = parseIds(memberIds.value);
    var existingChips = Array.from(selectedMembers.querySelectorAll('[data-member-id]'));
    existingChips.forEach(function (chip) {
        var id = chip.dataset.memberId.toUpperCase();
        var name = chip.querySelector('strong');
        selected[id] = { idNumber: id, fullName: name ? name.textContent : id };
    });
    var unresolvedIds = initialIds.filter(function (id) { return !selected[id]; });
    if (unresolvedIds.length) {
        findByIds(unresolvedIds).then(function (members) {
            members.forEach(function (member) {
                if (Object.keys(selected).length < 4) selected[member.idNumber] = member;
            });
            renderMembers();
            updateAuthorsDisplay();
        });
    }
    renderMembers();
    updateAuthorsDisplay();
})();
