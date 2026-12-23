document.querySelectorAll(".rating-field").forEach(field => {
    field.addEventListener("change", event => {
        if (event.target instanceof HTMLInputElement && event.target.type === "radio") {
            field.querySelector(".rating-value").textContent = `${event.target.value}/10`;
        }
    });
});
