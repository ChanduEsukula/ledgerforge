from langchain_ollama import ChatOllama
from langchain_core.tools import tool
from langchain_core.messages import HumanMessage, SystemMessage, ToolMessage

@tool
def get_transaction(transaction_id: str) -> dict:
    """Read a transaction by ID. Does not modify financial records."""
    records = {
        "TX-1042": {
            "transaction_id": "TX-1042",
            "amount": 500,
            "currency": "USD",
            "ledger_status": "POSTED",
            "outbox_status": "PENDING"
        }
    }
    return records.get(transaction_id, {"error": "Not found"})

llm = ChatOllama(
    model="qwen3.5:4b-q4_K_M",
    temperature=0,
    num_ctx=4096
).bind_tools([get_transaction])

messages = [
    SystemMessage(content=(
        "You are LedgerForge's read-only audit assistant. "
        "Use only retrieved evidence. Do not invent missing facts. "
        "Never claim to have changed financial records."
    )),
    HumanMessage(content=(
        "Investigate transaction TX-1042. "
        "Explain its ledger and outbox status."
    ))
]

response = llm.invoke(messages)
messages.append(response)

for call in response.tool_calls:
    if call["name"] != "get_transaction":
        raise ValueError("Unapproved tool requested")

    result = get_transaction.invoke(call["args"])

    messages.append(
        ToolMessage(
            content=str(result),
            tool_call_id=call["id"]
        )
    )

if not response.tool_calls:
    raise RuntimeError("Model did not request transaction evidence")

final_response = llm.invoke(messages)

if final_response.tool_calls:
    raise RuntimeError("Unexpected additional tool request")

print("\n--- LEDGERFORGE INVESTIGATION ---")
print(final_response.content)
