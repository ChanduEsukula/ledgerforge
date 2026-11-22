from typing import Literal
from pydantic import BaseModel, Field
from langchain_ollama import ChatOllama

class Investigation(BaseModel):
    transaction_id: str
    ledger_status: Literal["POSTED", "PENDING", "FAILED"]
    outbox_status: Literal["PENDING", "PUBLISHED", "FAILED"]
    safe_to_repost: bool
    explanation: str
    recommended_action: str

llm = ChatOllama(
    model="qwen3.5:4b-q4_K_M",
    temperature=0,
    num_ctx=4096
)

structured_llm = llm.with_structured_output(
    Investigation,
    method="json_schema"
)

result = structured_llm.invoke("""
Analyze this LedgerForge transaction:
Transaction ID: TX-1042
Amount: $500
Ledger status: POSTED
Outbox status: PENDING
Message broker: UNAVAILABLE

Report the observed statuses, explain what can be
concluded, and recommend the safest next step.
Never recommend reposting an already posted payment.
""")

print(result.model_dump_json(indent=2))
